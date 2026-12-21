using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record OperateTransitionWorkspace(
    IReadOnlyList<OperateConnectionSummary> Connections,
    IReadOnlyList<OperateResourceEditPreview> ResourceEdits,
    IReadOnlyList<OperateServiceDetail> Services,
    IReadOnlyList<OperateSettingsChange> SettingsChanges,
    IReadOnlyList<OperateCapabilityState> CapabilityStates)
{
    public IReadOnlyList<OperateConnectionSummary> FailingConnections =>
        Connections.Where(connection => connection.LastDiagnostic is not null).ToArray();

    public IReadOnlyList<OperateResourceEditPreview> ResourcesWithValidationIssues =>
        ResourceEdits.Where(resource => resource.ValidationIssues.Count > 0).ToArray();
}

public sealed record OperateConnectionsView(
    IReadOnlyList<OperateConnectionSummary> Connections,
    IReadOnlyList<OperateCapabilityState> CapabilityStates);

public sealed record OperateResourcesView(
    IReadOnlyList<OperateResourceEditPreview> ResourceEdits,
    IReadOnlyList<OperateCapabilityState> CapabilityStates);

public sealed record OperateServicesView(
    IReadOnlyList<OperateServiceDetail> Services,
    IReadOnlyList<OperateCapabilityState> CapabilityStates);

// The dataset page needs resources and services together; one read keeps the per-connection layer lists from being fetched twice.
public sealed record OperateDataView(
    IReadOnlyList<OperateResourceEditPreview> ResourceEdits,
    OperateServicesView Services);

public sealed record OperateSettingsView(
    IReadOnlyList<OperateSettingsChange> SettingsChanges,
    IReadOnlyList<OperateCapabilityState> CapabilityStates);

public sealed record OperateCapabilityState(
    string Surface,
    string State,
    string Contract,
    string Detail)
{
    public int? StatusCode { get; init; }
    public bool Retryable { get; init; }
    public double? RetryAfterSeconds { get; init; }

    public static OperateCapabilityState FromIssue(string surface, HonuaAdminEndpointIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return new(
            surface,
            issue.State,
            issue.Contract,
            issue.StatusCode is null || issue.State == "Unsupported" ? issue.Detail : $"{issue.Detail} HTTP {issue.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}.")
        {
            StatusCode = issue.StatusCode,
            Retryable = issue.Receipt?.Retryable ?? false,
            RetryAfterSeconds = issue.Receipt?.RetryAfterSeconds
        };
    }
}

public static class OperateCapabilityStateFilters
{
    public static IReadOnlyList<OperateCapabilityState> ForSurface(
        IReadOnlyList<OperateCapabilityState>? states,
        params string[] surfaces)
    {
        if (states is null || states.Count == 0)
        {
            return [];
        }

        var requestedSurfaces = surfaces
            .Append("Operate")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return states
            .Where(state => requestedSurfaces.Contains(state.Surface))
            .ToArray();
    }
}

public sealed record OperateConnectionSummary(
    string Id,
    string Name,
    string Provider,
    string Target,
    string Principal,
    string Status,
    string LastTested,
    OperateConnectionDiagnostic? LastDiagnostic);

public sealed record OperateConnectionDiagnostic(
    string Outcome,
    string FailureCode,
    string Summary,
    IReadOnlyList<OperateDiagnosticSignal> Signals,
    IReadOnlyList<string> OperatorActions,
    IReadOnlyDictionary<string, string> Evidence)
{
    public OperateConnectionDiagnostic ToSafeDiagnostic() =>
        this with
        {
            Summary = OperateSecretRedactor.Redact(Summary),
            Signals = Signals
                .Select(signal => signal with
                {
                    Message = OperateSecretRedactor.Redact(signal.Message)
                })
                .ToArray(),
            OperatorActions = OperatorActions
                .Select(OperateSecretRedactor.Redact)
                .ToArray(),
            Evidence = new ReadOnlyDictionary<string, string>(
                Evidence.ToDictionary(
                    entry => entry.Key,
                    entry => OperateSecretRedactor.Redact(entry.Value),
                    StringComparer.Ordinal))
        };
}

public sealed record OperateDiagnosticSignal(
    string Check,
    string Severity,
    string Message);

public sealed record OperateResourceEditPreview(
    string ResourceId,
    string Name,
    string Source,
    string DraftChange,
    string ValidationState,
    OperateBlastRadius BlastRadius,
    IReadOnlyList<OperateValidationIssue> ValidationIssues,
    IReadOnlyList<string> EditTabs)
{
    // The stored table behind the Dataset; import reports are looked up by it.
    public string? TableName { get; init; }

    public string? SchemaName { get; init; }
}

public sealed record OperateBlastRadius(
    IReadOnlyList<string> CatalogItems,
    IReadOnlyList<string> Services,
    IReadOnlyList<string> Layers,
    IReadOnlyList<string> SavedMaps,
    IReadOnlyList<string> ShareLinks,
    IReadOnlyList<string> GeneratedApps);

public sealed record OperateValidationIssue(
    string Severity,
    string Field,
    string Message,
    string OperatorResolution);

public sealed record OperateServiceDetail(
    string Name,
    string DisplayName,
    string ServiceType,
    string RuntimeStatus,
    string MetadataOwnership,
    IReadOnlyList<OperateServiceLayer> Layers,
    IReadOnlyList<OperateRuntimeSetting> RuntimeSettings,
    IReadOnlyList<OperateServiceEndpoint> Endpoints)
{
    public string? ConnectionId { get; init; }
    public string? FolderId { get; init; }
    public string? FolderName { get; init; }
    public string? PublicName { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> FolderMutationIssues { get; init; } = [];
    // Null when the server did not report the service's access policy.
    public bool? AnonymousRead { get; init; }
    public int? ReportedLayerCount { get; init; }
    public int LayerCount => ReportedLayerCount ?? Layers.Count;
    public string? PublicServiceName => FolderId is not null && string.IsNullOrWhiteSpace(FolderName) ? null : PublicName ?? Name;
    // The path the endpoint URLs use, or null while the service's Folder name is unresolved.
    public string? PublicPath => PublicServiceName is not { } name ? null
        : string.IsNullOrWhiteSpace(FolderName) ? name : $"{FolderName}/{name}";
    // PublicPath for display: an unresolved Folder is marked rather than shown as the root.
    public string DisplayPath => PublicPath ?? $"…/{PublicName ?? Name}";
    // ServiceType lists the enabled protocols, comma separated.
    public IReadOnlyList<string> Protocols =>
        ServiceType.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    public ConsoleServiceCategory ServiceCategory => ConsoleServiceKind.Classify(Protocols);
    public bool IsLayerService => ServiceCategory == ConsoleServiceCategory.Data;
    public bool Serves(string protocol) => Protocols.Contains(protocol, StringComparer.OrdinalIgnoreCase);
}

public sealed record OperateServiceLayer(
    int LayerId,
    string Name,
    string Geometry,
    string CanonicalResourceId,
    string CanonicalResourceName,
    // Layer's cached extent as [minLng, minLat, maxLng, maxLat] in EPSG:4326, or null when the
    // server has no stored extent for it yet. Lets a map preview frame the data instead of the world.
    double[]? Extent = null,
    bool Enabled = true)
{
    public string? ServiceName { get; init; }
    public ServiceLayerIndex? ServiceLayerIndex { get; init; }
    public int? Srid { get; init; }
    public string? ConnectionId { get; init; }
    public string? ConnectionName { get; init; }
    public string? Schema { get; init; }
    public string? Table { get; init; }
    public string? Description { get; init; }
}

public sealed record OperateRuntimeSetting(
    string Name,
    string Value,
    string ApplyScope,
    bool RequiresRestart);

public sealed record OperateServiceEndpoint(
    string Name,
    string? Url,
    string Status);

public sealed record OperateSettingsChange(
    string Id,
    string Category,
    string Name,
    string ProposedChange,
    string ApplyScope,
    bool RequiresRestart,
    string RestartRequirement,
    string PolicyState);

public static partial class OperateSecretRedactor
{
    private const string RedactedValue = "[redacted]";

    public static string Redact(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var redacted = RawConnectionStringPattern().Replace(value, RedactedValue);
        redacted = NamedConnectionStringPattern().Replace(redacted, match => $"{match.Groups["name"].Value}={RedactedValue}");
        redacted = AuthorizationBearerPattern().Replace(redacted, match => $"{match.Groups["prefix"].Value}Bearer {RedactedValue}");
        redacted = BearerPattern().Replace(redacted, $"Bearer {RedactedValue}");
        redacted = SecretReferencePattern().Replace(redacted, match =>
        {
            var scope = match.Groups["scope"].Value;
            var identifier = match.Groups["identifier"].Value;
            return $"secret://{scope}/{identifier}/{RedactedValue}";
        });
        redacted = SensitiveKeyValuePattern().Replace(redacted, match => $"{match.Groups["name"].Value}={RedactedValue}");

        return redacted;
    }

    [GeneratedRegex(
        @"(?ix)
        \b
        (?:
            Server|Host|Data\ Source|Address|Addr|Network\ Address|Database|Initial\ Catalog
        )\s*=\s*[^;\r\n]+
        (?:
            ;
            [^;\r\n=]+\s*=\s*[^;\r\n]+
        ){2,}
        ;?",
        RegexOptions.CultureInvariant)]
    private static partial Regex RawConnectionStringPattern();

    [GeneratedRegex(
        @"(?ix)
        \b(?<name>connection(?:[_\s-]?string)?)\s*[:=]\s*
        (?:""[^""]*""|'[^']*'|[^\r\n]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex NamedConnectionStringPattern();

    [GeneratedRegex(
        @"(?i)(?<prefix>\bAuthorization\s*:\s*)Bearer\s+[A-Za-z0-9._~+/=-]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationBearerPattern();

    [GeneratedRegex(
        @"(?i)\bBearer\s+[A-Za-z0-9._~+/=-]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(
        @"secret://(?<scope>[A-Za-z0-9_.-]+)/(?<identifier>[A-Za-z0-9_.-]+)(?:/[A-Za-z0-9_.:/@+-]+)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretReferencePattern();

    [GeneratedRegex(
        @"(?ix)
        \b(?<name>
            password|pwd|passcode|
            api[_\s-]?key|
            access[_\s-]?token|
            refresh[_\s-]?token|
            client[_\s-]?secret|
            shared[_\s-]?secret
        )\s*[:=]\s*
        (?:""[^""]*""|'[^']*'|[^;,\s]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveKeyValuePattern();
}
