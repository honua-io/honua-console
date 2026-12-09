using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Sdk.GeoServices.FeatureServer;
using Honua.Sdk.GeoServices.FeatureServer.Exceptions;

namespace Honua.Console.Shell.Services;

// popupInfo and drawingInfo are stored on the layer, not on each service exposure, so every exposure shares one entry.
public sealed class ServerOperateLayerStyleOverrideDataSource : IOperateLayerStyleOverrideDataSource
{
    internal const string Surface = "Layer presentation overrides";
    internal const string PopupContract = "GET/PUT /api/v1/admin/metadata/layers/{id}/popup-info";
    internal const string DrawingContract = "GET/PUT /api/v1/admin/metadata/layers/{id}/drawing-info";
    private const string ProjectionContract = "GET /api/v1/admin/services (layer projection)";

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly IOperateTransitionDataSource _operate;
    private readonly IHonuaAdminOperateClient _admin;
    private readonly HonuaFeatureServerClient? _featureServer;

    public ServerOperateLayerStyleOverrideDataSource(
        IOperateTransitionDataSource operate,
        IHonuaAdminOperateClient admin,
        HonuaFeatureServerClient? featureServer = null)
    {
        _operate = operate ?? throw new ArgumentNullException(nameof(operate));
        _admin = admin ?? throw new ArgumentNullException(nameof(admin));
        _featureServer = featureServer;
    }

    public async Task<OperateLayerStyleOverrideView> GetOverridesAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var (exposures, notFound) = await ResolveLayerAsync(resourceId, cancellationToken).ConfigureAwait(false);
        if (notFound is { } missing)
        {
            return new OperateLayerStyleOverrideView(resourceId, [], missing);
        }

        var first = exposures[0];
        var layerId = first.Layer.LayerId;

        var popup = await _admin.GetLayerPopupInfoAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (popup.Issue is { } popupIssue)
        {
            return new OperateLayerStyleOverrideView(resourceId, [], ToBindingState(PopupContract, popupIssue));
        }

        var drawing = await _admin.GetLayerDrawingInfoAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (drawing.Issue is { } drawingIssue)
        {
            return new OperateLayerStyleOverrideView(resourceId, [], ToBindingState(DrawingContract, drawingIssue));
        }

        var stored = drawing.Data?.Document;
        var served = IsEmpty(stored) ? await ReadServedDrawingAsync(first, cancellationToken).ConfigureAwait(false) : null;

        // Every exposure shares the same canonical resource (and thus the same stored presentation), so
        // one entry represents the layer; its service name is taken from the first exposure for display.
        return BuildOverrideView(resourceId, first, new(popup.Data?.Document, stored, served));
    }

    // Without a served document the builder falls back to its own defaults, so a failed read only loses the seed.
    private async Task<JsonElement?> ReadServedDrawingAsync(OperateLayerExposure exposure, CancellationToken cancellationToken)
    {
        if (_featureServer is null
            || exposure.Layer.ServiceLayerIndex is not { } index
            || string.IsNullOrWhiteSpace(exposure.Service.Name))
        {
            return null;
        }

        try
        {
            using var metadata = await _featureServer.GetLayerMetadataAsync(exposure.Service.Name, index.Value, cancellationToken).ConfigureAwait(false);
            return metadata.RootElement.TryGetProperty("drawingInfo", out var drawingInfo) && drawingInfo.ValueKind == JsonValueKind.Object
                ? drawingInfo.Clone()
                : null;
        }
        catch (Exception ex) when (ex is HonuaFeatureServerException or HttpRequestException or JsonException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private sealed record LayerPresentationDocuments(JsonElement? Popup, JsonElement? Drawing, JsonElement? ServedDrawing);

    private static OperateLayerStyleOverrideView BuildOverrideView(
        string resourceId,
        OperateLayerExposure first,
        LayerPresentationDocuments documents)
    {
        var layerId = first.Layer.LayerId;
        var layer = new OperateLayerStyleOverride(
            LayerId: layerId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ServiceName: first.Service.Name,
            LayerName: first.Layer.Name,
            PopupInfoJson: Pretty(documents.Popup),
            DrawingInfoJson: Pretty(documents.Drawing))
        {
            ServedDrawingInfoJson = Pretty(documents.ServedDrawing)
        };

        return new OperateLayerStyleOverrideView(resourceId, [layer])
        {
            LayerId = layerId,
            CanonicalResourceId = first.Layer.CanonicalResourceId,
            GeometryType = first.Layer.Geometry
        };
    }

    public async Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(
        OperateLayerStyleOverrideEdit edit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edit);

        var (_, notFound) = await ResolveLayerAsync(edit.ResourceId, cancellationToken).ConfigureAwait(false);
        if (notFound is { } missing)
        {
            return OperateLayerStyleOverrideSaveResult.Blocked(missing);
        }

        if (!int.TryParse(edit.LayerId, out var layerId))
        {
            return OperateLayerStyleOverrideSaveResult.Blocked(new OperateLayerStyleBindingState(
                Surface,
                OperateLayerStyleBindingState.Unsupported,
                PopupContract,
                $"The layer id '{edit.LayerId}' is not numeric."));
        }

        // Parse the editor text into the raw documents up front so an invalid edit never reaches the server.
        if (!TryParseDocument(edit.PopupInfoJson, out var popupDoc, out var popupError))
        {
            return BlockedParse(PopupContract, "popup-info", popupError);
        }

        if (!TryParseDocument(edit.DrawingInfoJson, out var drawingDoc, out var drawingError))
        {
            return BlockedParse(DrawingContract, "drawing-info", drawingError);
        }

        var popupResult = await _admin.UpdateLayerPopupInfoAsync(layerId, popupDoc, cancellationToken).ConfigureAwait(false);
        if (popupResult.Issue is { } popupIssue)
        {
            return OperateLayerStyleOverrideSaveResult.Blocked(ToBindingState(PopupContract, popupIssue));
        }

        var drawingResult = await _admin.UpdateLayerDrawingInfoAsync(layerId, drawingDoc, cancellationToken).ConfigureAwait(false);
        if (drawingResult.Issue is { } drawingIssue)
        {
            return OperateLayerStyleOverrideSaveResult.Blocked(ToBindingState(DrawingContract, drawingIssue));
        }

        return new OperateLayerStyleOverrideSaveResult(Succeeded: true) { Warning = UnrenderedWarning(drawingDoc) };
    }

    // honua-server converts only these renderer types, matched case-sensitively, for its own map images and
    // legends; for any other saved renderer it stores a default style while clients still read the renderer.
    private static readonly string[] ServerRenderedRendererTypes = ["simple", "uniqueValue", "classBreaks"];

    private static string? UnrenderedWarning(JsonElement? drawingInfo)
    {
        if (drawingInfo is not { } document) return null;
        var type = document.TryGetProperty("renderer", out var renderer)
            && renderer.ValueKind == JsonValueKind.Object
            && renderer.TryGetProperty("type", out var rendererType)
            && rendererType.ValueKind == JsonValueKind.String
                ? rendererType.GetString()
                : null;
        if (type is not null && ServerRenderedRendererTypes.Contains(type, StringComparer.Ordinal)) return null;
        var described = type is null ? "has no renderer" : $"uses a '{type}' renderer";
        return $"Saved, but this drawing info {described}. honua-server draws only simple, uniqueValue and classBreaks renderers, " +
            "matching the type name exactly, so its map images and legends use a default style instead; clients that read the drawing info still receive it.";
    }

    private async Task<(IReadOnlyList<OperateLayerExposure> Exposures, OperateLayerStyleBindingState? NotFound)> ResolveLayerAsync(
        string resourceId,
        CancellationToken cancellationToken)
    {
        var view = await _operate.GetLayerViewAsync(resourceId, cancellationToken).ConfigureAwait(false);
        var exposures = view.FindExposures(resourceId);
        if (exposures.Count > 0)
        {
            return (exposures, null);
        }

        if (view.ReadFailure() is { } failure)
        {
            return ([], new OperateLayerStyleBindingState(
                Surface,
                failure.State == OperateLayerLookup.MissingPermissionState
                    ? OperateLayerStyleBindingState.Forbidden
                    : OperateLayerStyleBindingState.Unavailable,
                ProjectionContract,
                failure.ReadFailureMessage()));
        }

        return ([], new OperateLayerStyleBindingState(
            Surface,
            OperateLayerStyleBindingState.MissingBinding,
            ProjectionContract,
            $"No layer matching resource '{resourceId}' was found on the connected honua-server, so its "
            + "presentation cannot be authored."));
    }

    private static OperateLayerStyleOverrideSaveResult BlockedParse(string contract, string label, string? detail) =>
        OperateLayerStyleOverrideSaveResult.Blocked(new OperateLayerStyleBindingState(
            Surface,
            OperateLayerStyleBindingState.Unsupported,
            contract,
            $"The {label} document is not valid JSON: {detail}"));

    // A blank editor value clears the stored document (null); otherwise it must parse to a JSON object.
    private static bool TryParseDocument(string? text, out JsonElement? document, out string? error)
    {
        document = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        try
        {
            using var parsed = JsonDocument.Parse(text);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "the document must be a JSON object.";
                return false;
            }

            document = parsed.RootElement.Clone();
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool IsEmpty(JsonElement? document) =>
        document is not { } element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;

    private static string Pretty(JsonElement? document) =>
        IsEmpty(document) ? string.Empty : JsonSerializer.Serialize(document!.Value, WriteOptions);

    private static OperateLayerStyleBindingState ToBindingState(string contract, HonuaAdminEndpointIssue issue)
    {
        if (issue.State is "Unavailable" or "Throttled")
        {
            // A temporary failure, not a missing binding. Only a transport failure (no HTTP status) carries a raw
            // client error, so only that one is reworded; a server error keeps the server's own detail.
            return new OperateLayerStyleBindingState(
                Surface,
                OperateLayerStyleBindingState.Unavailable,
                contract,
                issue.StatusCode is null ? OperateLayerLookup.TemporaryFailureMessage : issue.Detail);
        }

        var state = issue.State switch
        {
            "Missing permission" => OperateLayerStyleBindingState.Forbidden,
            "Unsupported" => OperateLayerStyleBindingState.Unsupported,
            _ => OperateLayerStyleBindingState.MissingBinding,
        };

        return new OperateLayerStyleBindingState(Surface, state, contract, issue.Detail);
    }
}
