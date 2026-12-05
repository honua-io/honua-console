namespace Honua.Console.Shell.Models;

public enum FeatureEditingState
{
    On,
    Off,
    NoFeatureService,
    Unknown
}

public sealed record FeatureEditingUrl(string Label, string Url);

// Where a layer's features are edited: the Console manages the layer, and clients edit its features.
public static class FeatureEditingPresentation
{
    public const string OgcFeaturesLabel = "OGC API Features";

    public static FeatureEditingState StateOf(IReadOnlyList<OperateLayerExposure> exposures, ConsoleLayerSettingsSnapshot? settings)
    {
        if (!exposures.Any(exposure => exposure.Service.Serves(PublishProtocolCatalog.Protocols.FeatureServer)))
            return FeatureEditingState.NoFeatureService;
        if (settings is not { EditingHydrated: true }) return FeatureEditingState.Unknown;
        return settings.AllowCreate == true || settings.AllowUpdate == true || settings.AllowDelete == true
            ? FeatureEditingState.On
            : FeatureEditingState.Off;
    }

    public static IReadOnlyList<FeatureEditingUrl> UrlsFor(IReadOnlyList<OperateLayerExposure> exposures) =>
        exposures.SelectMany(UrlsFor).DistinctBy(url => url.Url, StringComparer.Ordinal).ToArray();

    private static IEnumerable<FeatureEditingUrl> UrlsFor(OperateLayerExposure exposure)
    {
        var featureServer = EndpointUrl(exposure.Service, PublishProtocolCatalog.Protocols.FeatureServer);
        if (featureServer is not null && exposure.Layer.ServiceLayerIndex is { } index)
            yield return new("FeatureServer layer", $"{featureServer.TrimEnd('/')}/{index.Value}");
        if (EndpointUrl(exposure.Service, PublishProtocolCatalog.Protocols.OgcFeatures) is { } ogcFeatures)
            yield return new(OgcFeaturesLabel, ogcFeatures);
    }

    public static bool HasFeatureServerLayer(OperateLayerExposure exposure) =>
        exposure.Service.Serves(PublishProtocolCatalog.Protocols.FeatureServer) && exposure.Layer.ServiceLayerIndex is not null;

    private static string? EndpointUrl(OperateServiceDetail service, string protocol) =>
        service.Endpoints.FirstOrDefault(endpoint =>
            string.Equals(endpoint.Name, protocol, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(endpoint.Url))?.Url;
}
