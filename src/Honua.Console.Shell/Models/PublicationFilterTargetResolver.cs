using System.Globalization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record PublicationFilterTarget(
    string PublicationId,
    PublicationServiceRef Service)
{
    public string ServiceName => Service.Name;

    public string ServiceDisplayName => Service.DisplayName;

    public ServiceLayerIndex ServiceLayerIndex => Service.LayerIndex;
}

public sealed record PublicationServiceRef(
    string Name,
    string DisplayName,
    ServiceLayerIndex LayerIndex);

public sealed record PublicationFilterResolution(
    IReadOnlyList<PublicationFilterTarget> Targets,
    string? Error = null);

public static class PublicationFilterTargetResolver
{
    private const int MaxLayerIdLength = 256;

    public static bool IsValidPublicationId(string? layerId) =>
        !string.IsNullOrWhiteSpace(layerId)
        && layerId.Length <= MaxLayerIdLength
        && !layerId.Any(char.IsControl);

    public static PublicationFilterResolution Resolve(
        IReadOnlyList<OperateLayerExposure> exposures,
        IReadOnlyList<DiscoveryPublicationImpact> affectedPublications)
    {
        var targets = new List<PublicationFilterTarget>();
        foreach (var exposure in exposures.OrderBy(static e => e.Service.Name, StringComparer.OrdinalIgnoreCase))
        {
            var (target, error) = ResolveExposureTarget(exposure, affectedPublications);
            if (error is not null)
            {
                return new PublicationFilterResolution([], error);
            }

            if (target is not null)
            {
                targets.Add(target);
            }
        }

        return new PublicationFilterResolution(targets);
    }

    private static (PublicationFilterTarget? Target, string? Error) ResolveExposureTarget(
        OperateLayerExposure exposure,
        IReadOnlyList<DiscoveryPublicationImpact> affectedPublications)
    {
        if (exposure.Layer.ServiceLayerIndex is not { } index)
        {
            return (null, null);
        }

        var indexText = index.Value.ToString(CultureInfo.InvariantCulture);
        var matches = affectedPublications
            .Where(publication =>
                string.Equals(publication.ServiceName, exposure.Service.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(publication.Identifier?.Trim(), indexText, StringComparison.Ordinal))
            .Select(static publication => publication.PublicationId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (matches.Length == 0)
        {
            return (null, null);
        }

        if (matches.Length > 1)
        {
            return (null, $"Multiple published layer identifiers matched {exposure.Service.DisplayName} (layer {indexText}). Cannot safely edit a per-layer definition query.");
        }

        var publicationId = matches[0];
        if (!IsValidPublicationId(publicationId))
        {
            return (null, $"honua-server returned an invalid published layer identifier for {exposure.Service.DisplayName} (layer {indexText}).");
        }

        return (new PublicationFilterTarget(
            publicationId,
            new PublicationServiceRef(exposure.Service.Name, exposure.Service.DisplayName, index)), null);
    }
}
