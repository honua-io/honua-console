using System.Globalization;
using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleFileImportOperation(
    IHonuaAdminOperateClient client, IConsoleAuthorityBindingValidator? authority = null) : IConsoleFileImportOperation
{
    private const string RejectedState = "Rejected";
    private const string ImportWarningCode = "import.warning";
    private const string FeaturePathPrefix = "/features/";
    private const string ReviewFile = "Your user or environment changed. Choose the file again in the intended environment.";

    public async Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default)
    {
        var result = await client.GetImportFormatsAsync(cancellationToken).ConfigureAwait(false);
        return result.Data?.SupportedExtensions ?? [];
    }

    public async Task<ConsoleFileImportPreview> PreviewAsync(
        byte[] bytes, string fileName, CancellationToken cancellationToken = default, string? sourceLayer = null)
    {
        var binding = authority is null ? null : await authority.CaptureAsync(cancellationToken);
        if (binding is null) return new() { State = "Sign-in required", Detail = "Sign in to the selected environment before checking the file." };
        if (!IsLayerName(sourceLayer)) return new() { State = "Invalid layer", Detail = "Choose a layer from this file." };
        var result = await client.PreviewImportFileAsync(bytes, fileName, binding, cancellationToken, sourceLayer).ConfigureAwait(false);
        if (!await authority!.IsCurrentAsync(binding, cancellationToken)) return new() { State = "Target changed", Detail = ReviewFile };
        var layers = MapLayers(result.Data);
        var previewed = PreviewedLayer(result.Data, layers, sourceLayer);
        if (result.Data?.CoordinateSystem is { } coordinateSystem && IsUsable(coordinateSystem))
            return new()
            {
                Succeeded = true,
                State = "Checked",
                CoordinateSystem = coordinateSystem,
                AuthorityBinding = binding,
                Warnings = FormatWarnings(result.Data.Warnings),
                Layers = layers,
                PreviewedLayer = previewed
            };
        if (result.Issue is null)
            return new()
            {
                Succeeded = true,
                State = "Unchecked",
                AuthorityBinding = binding,
                Warnings = FormatWarnings(result.Data?.Warnings),
                Layers = layers,
                PreviewedLayer = previewed
            };
        if (IsPreviewTooLarge(result.Issue))
        {
            var undeclared = new HonuaAdminImportCoordinateSystem
            {
                DetectionMethod = "unknown",
                RequiresSourceOverride = true
            };
            if (IsUsable(undeclared))
                return new()
                {
                    Succeeded = true,
                    State = "Source required",
                    CoordinateSystem = undeclared,
                    AuthorityBinding = binding,
                    Warnings = [ConsoleFileImportPreview.PreviewTooLargeWarning],
                    Layers = layers,
                    PreviewedLayer = previewed
                };
        }
        return new()
        {
            State = result.Issue?.State ?? "Unavailable",
            Detail = result.Issue?.Detail ?? "This server cannot report the file’s coordinate system. Check its import capability before continuing."
        };
    }

    public async Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(
        string query, string binding, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length > 128)
            return OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(OperateSectionStatus.Unavailable, "Enter an EPSG code or name using at most 128 characters.");
        if (authority is null || !await authority.IsCurrentAsync(binding, cancellationToken))
            return OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(OperateSectionStatus.Unavailable, ReviewFile);
        var result = await client.SearchCoordinateSystemsAsync(query, binding, cancellationToken).ConfigureAwait(false);
        if (!await authority.IsCurrentAsync(binding, cancellationToken))
            return OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(OperateSectionStatus.Unavailable, ReviewFile);
        if (result.Data is { } data && data.Items is { Count: <= 20 } items
            && items.All(item => item is not null && item.Code > 0 && !string.IsNullOrWhiteSpace(item.Name))
            && items.DistinctBy(item => item.Code).Count() == items.Count)
            return OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Allowed(data);
        return OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(OperateSectionStatus.Unavailable,
            result.Issue?.Detail ?? "Coordinate systems could not be read. Search again before choosing one.");
    }

    public async Task<ConsoleFileImportResult> ImportAsync(ConsoleFileImportCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.AuthorityBinding) || authority is not { } bindingValidator)
            return new() { State = "Target unverified", Detail = "Check the file’s coordinate system before importing." };
        if (!await bindingValidator.IsCurrentAsync(command.AuthorityBinding, cancellationToken))
            return new() { State = "Target changed", Detail = ReviewFile };
        if (!IsLayerName(command.SourceLayer))
            return new() { State = "Invalid layer", Detail = "Choose a layer from this file." };
        var reportsCoordinates = command.SourceSrid is not null || command.TargetSrid is not null || command.ExpectedSourceSrid is not null;
        if (reportsCoordinates && (command.SourceSrid is <= 0 || command.TargetSrid is <= 0))
            return new() { State = "Invalid coordinate system", Detail = "Choose a supported coordinate system before importing." };

        var expectedSource = command.SourceSrid ?? command.ExpectedSourceSrid;
        if (reportsCoordinates && expectedSource is not > 0)
            return new() { State = "Source unverified", Detail = "Check the file and choose its source coordinate system before importing." };
        var expected = reportsCoordinates ? new ConsoleFileImportExpectation(expectedSource!.Value, command.TargetSrid ?? expectedSource.Value) : null;
        var result = await ConsoleBoundWrite.SendAsync(
            () => client.ImportFileBoundAsync(new(command.FileContent, command.FileName, command.TableName,
                command.TargetSchema, command.SourceSrid, command.TargetSrid,
                string.IsNullOrWhiteSpace(command.SourceLayer) ? null : command.SourceLayer.Trim())
            { LoadMode = command.LoadMode },
                command.AuthorityBinding, cancellationToken),
            () => bindingValidator.IsCurrentAsync(command.AuthorityBinding, CancellationToken.None)).ConfigureAwait(false);
        if (LeavesImportOpen(result.Issue))
            return ConsoleFileImportResult.Unverified(command.TableName, command.LoadMode);
        if (result.Data is { JobId.Length: > 0 } queued)
            return ConsoleFileImportResult.Queued(command.TableName, queued.JobId) with { AuthorityBinding = command.AuthorityBinding, ExpectedCoordinates = expected, LoadMode = command.LoadMode };
        if (reportsCoordinates && result.Data is { Success: true } imported && (imported.SourceSrid is not > 0 || imported.StoredSrid is not > 0 || imported.Reprojected is null))
            return new() { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail, LoadMode = command.LoadMode };
        // A 200 answer may still report a failed import with success=false.
        if (result.Data is { } data)
        {
            var reported = new ConsoleFileImportReceiptCoordinates { SourceSrid = data.SourceSrid, StoredSrid = data.StoredSrid, Reprojected = data.Reprojected };
            var mismatch = data.Success && expected is not null && !expected.Matches(reported);
            return new()
            {
                Succeeded = data.Success && !mismatch,
                State = mismatch ? ConsoleFileImportResult.CoordinateSystemMismatchState : data.Success ? "Imported" : RejectedState,
                Detail = mismatch ? expected!.MismatchDetail(reported)
                    : data.Success ? ConsoleFileImportOutcomeText.Describe(data.FeatureCount, data.TargetChange)
                    : ConsoleFileImportLayerChoice.DescribeFailure(data.ErrorMessage),
                TableName = data.TableName,
                PhysicalTableName = data.PhysicalTableName,
                Schema = data.Schema,
                FeatureCount = data.FeatureCount,
                SourceSrid = data.SourceSrid,
                StoredSrid = data.StoredSrid,
                Reprojected = data.Reprojected,
                ValidationErrors = (data.ValidationErrors ?? []).Select(DescribeValidationIssue).ToArray(),
                Warnings = FormatWarnings(data.Warnings),
                ReportId = ConsoleFileImportResult.ReportIdFrom(data.ReportUrl)
            };
        }
        return result.Issue?.Receipt?.Code == HonuaAdminImportProblemCodes.TargetExists
            ? ConsoleFileImportResult.TargetExists(command.TableName)
            : Refused(result.Issue);
    }

    private static bool LeavesImportOpen(HonuaAdminEndpointIssue? issue) => issue switch
    {
        { State: ConsoleWriteOutcome.UnverifiedState } or { StatusCode: 408 or 502 or 504 } => true,
        { StatusCode: 500 } => issue.Receipt?.Code.StartsWith(HonuaAdminImportProblemCodes.OutcomePrefix, StringComparison.Ordinal) != true,
        _ => false
    };

    // The job is read only under the user and environment that queued it; after a switch the table is checked instead.
    public async Task<ConsoleFileImportResult> ReadImportJobAsync(ConsoleFileImportResult pending, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentException.ThrowIfNullOrWhiteSpace(pending.PendingJobId);
        if (pending.AuthorityBinding is not { } binding || authority is null || !await authority.IsCurrentAsync(binding, cancellationToken))
            return ConsoleFileImportResult.Unverified(pending.TableName ?? string.Empty, pending.LoadMode);
        var read = await client.GetImportJobAsync(pending.PendingJobId, binding, cancellationToken).ConfigureAwait(false);
        return await authority.IsCurrentAsync(binding, cancellationToken)
            ? ConsoleFileImportJobProgress.From(pending, read)
            : ConsoleFileImportResult.Unverified(pending.TableName ?? string.Empty, pending.LoadMode);
    }

    // A refused import is an RFC 7807 problem whose errors list holds the per-row issues and the import's warnings.
    private static ConsoleFileImportResult Refused(HonuaAdminEndpointIssue? issue)
    {
        var errors = issue?.FieldErrors ?? [];
        return new()
        {
            State = issue?.StatusCode == (int)HttpStatusCode.RequestEntityTooLarge ? RejectedState : issue?.State ?? "Unavailable",
            Detail = ConsoleFileImportLayerChoice.DescribeFailure(issue?.Detail ?? "The server did not accept the file-import request."),
            ValidationErrors = errors.Where(error => error.Code != ImportWarningCode).Select(DescribeFieldError).ToArray(),
            Warnings = FormatWarnings(errors.Where(error => error.Code == ImportWarningCode).Select(error => error.Message))
        };
    }

    private static IReadOnlyList<string> FormatWarnings(IEnumerable<string>? warnings) =>
        warnings is null ? [] : warnings.Select(FormatWarning).ToArray();

    internal static string FormatWarning(string warning)
    {
        if (string.IsNullOrWhiteSpace(warning)) return warning;
        return warning
            .Replace("import again with sourceSrid set to its EPSG code", "choose its EPSG code in the Source coordinate system picker and import again", StringComparison.OrdinalIgnoreCase)
            .Replace("Supply the EPSG code of the source CRS as sourceSrid.", "Choose the source coordinate system in the picker above.", StringComparison.OrdinalIgnoreCase)
            .Replace("Supply the EPSG code of the data's coordinate system as sourceSrid.", "Choose the data's coordinate system in the picker above.", StringComparison.OrdinalIgnoreCase)
            .Replace("import again without sourceSrid or with sourceSrid ", "clear the Source coordinate system override or choose EPSG:", StringComparison.OrdinalIgnoreCase);
    }

    private static string DescribeValidationIssue(HonuaAdminImportValidationIssue issue) => DescribeRowIssue(
        Locate(issue.FeatureIndex is { } index ? FeatureLabel(index) : null, issue.Field), $"{issue.Code}: {issue.Message}");

    private static string DescribeFieldError(HonuaFieldValidationError error) =>
        DescribeRowIssue(Locate(FeatureLocation(error.Path), error.FieldId), $"{error.Code}: {error.Message}");

    private static string DescribeRowIssue(string location, string reason) =>
        location.Length == 0 ? reason : $"{location} — {reason}";

    private static string Locate(string? feature, string? field) =>
        string.Join(", ", new[] { feature, field }.Where(value => !string.IsNullOrWhiteSpace(value)));

    private static string? FeatureLocation(string? path) =>
        path is not null && path.StartsWith(FeaturePathPrefix, StringComparison.Ordinal)
            && int.TryParse(path.AsSpan(FeaturePathPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? FeatureLabel(index)
            : path;

    private static string FeatureLabel(int index) => $"Feature index {index.ToString(CultureInfo.InvariantCulture)}";

    private static bool IsPreviewTooLarge(HonuaAdminEndpointIssue? issue)
    {
        if (issue is null) return false;
        if (issue.StatusCode == 413) return true;
        var detail = issue.Detail;
        return detail.Contains("maximum allowed size", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("maximum payload size", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("payload exceeds", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsListedLayer(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 129 && name.All(ch => !char.IsControl(ch));

    private static bool IsLayerName(string? sourceLayer) => sourceLayer is null || IsListedLayer(sourceLayer);

    private static IReadOnlyList<ConsoleFileImportLayer> MapLayers(HonuaAdminImportPreview? data)
    {
        if (data is null) return [];
        IEnumerable<ConsoleFileImportLayer> layers = data.Layers.Count > 0
            ? data.Layers.Where(layer => IsListedLayer(layer.Name)).Select(layer => new ConsoleFileImportLayer(
                layer.Name.Trim(),
                string.IsNullOrWhiteSpace(layer.GeometryType) ? null : layer.GeometryType.Trim(),
                layer.Srid is > 0 ? layer.Srid : null))
            : data.AvailableLayers.Where(IsListedLayer).Select(name => new ConsoleFileImportLayer(name!.Trim(), null, null));
        return layers.DistinctBy(layer => layer.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? PreviewedLayer(HonuaAdminImportPreview? data, IReadOnlyList<ConsoleFileImportLayer> layers, string? requested)
    {
        if (layers.Count == 0) return null;
        var named = data?.PreviewedLayer;
        if (!string.IsNullOrWhiteSpace(named))
            return layers.FirstOrDefault(layer => string.Equals(layer.Name, named, StringComparison.OrdinalIgnoreCase))?.Name;
        var requestedKnown = string.IsNullOrWhiteSpace(requested)
            || layers.Any(layer => string.Equals(layer.Name, requested, StringComparison.OrdinalIgnoreCase));
        return requestedKnown && (string.IsNullOrWhiteSpace(requested) || string.Equals(requested, layers[0].Name, StringComparison.OrdinalIgnoreCase))
            ? layers[0].Name
            : null;
    }

    private static bool IsUsable(HonuaAdminImportCoordinateSystem system) =>
        system.DetectionMethod is "file-metadata" or "format-defined" or "assumed" or "unknown"
        && (system.DetectedSrid is null or > 0)
        && (system.RequiresSourceOverride ? system.EffectiveSourceSrid is null
            : system.DetectedSrid is > 0 && system.EffectiveSourceSrid == system.DetectedSrid)
        && (system.DetectedCrs is null || system.DetectedCrs.Code == system.DetectedSrid && !string.IsNullOrWhiteSpace(system.DetectedCrs.Name))
        && system.StoredSrid == system.EffectiveSourceSrid && system.TargetSrid is null && !system.Reprojected;
}
