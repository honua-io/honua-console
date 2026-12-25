using System.Text.Json;
using Xunit;

namespace Honua.Console.IntegrationTests;

public sealed partial class ServerStateVerifier
{
    // A layer's number in a service is not its storage id, so it is read from the service's own list.
    public async Task<int> GetServiceLayerNumberAsync(
        string serviceName,
        string layerName,
        CancellationToken cancellationToken = default)
    {
        var path = $"/rest/services/{Uri.EscapeDataString(serviceName)}/FeatureServer?f=json";
        using var service = await GetJsonAsync(path, cancellationToken).ConfigureAwait(false);
        var numbers = service is null ? [] : ServiceLayerNumbersNamed(service.RootElement, layerName);
        Assert.True(
            numbers.Length == 1,
            $"{path} must list one layer named '{layerName}', but it returned: {service?.RootElement.GetRawText() ?? "no document"}");
        return numbers[0];
    }

    private static int[] ServiceLayerNumbersNamed(JsonElement service, string layerName) =>
        service.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array
            ? [.. layers.EnumerateArray()
                .Where(layer => layer.GetProperty("name").GetString() == layerName)
                .Select(layer => layer.GetProperty("id").GetInt32())]
            : [];
}
