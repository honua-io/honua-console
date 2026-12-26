using System.Globalization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record PublicationFilterTarget(
    string PublicationId,
    string ServiceName,
    string ServiceDisplayName,
    ServiceLayerIndex ServiceLayerIndex);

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
            if (exposure.Layer.ServiceLayerIndex is not { } index)
            {
                continue;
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
                continue;
            }

            if (matches.Length > 1)
            {
                return new PublicationFilterResolution(
                    [],
                    $"Multiple published layer identifiers matched {exposure.Service.DisplayName} (layer {indexText}). Cannot safely edit a per-layer definition query.");
            }

            var publicationId = matches[0];
            if (!IsValidPublicationId(publicationId))
            {
                return new PublicationFilterResolution(
                    [],
                    $"honua-server returned an invalid published layer identifier for {exposure.Service.DisplayName} (layer {indexText}).");
            }

            targets.Add(new PublicationFilterTarget(
                publicationId,
                exposure.Service.Name,
                exposure.Service.DisplayName,
                index));
        }

        return new PublicationFilterResolution(targets);
    }
}
