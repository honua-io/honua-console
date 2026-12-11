namespace Honua.Console.Shell.Services;

// Browser previews on the static host call the configured Honua API. The legacy host keeps its proxy routes.
public interface IConsolePreviewAddress
{
    string? LayerStyle(string? environmentId, string publicationId);

    // The server fetches default basemap tiles itself, so the provider token never reaches the browser.
    string? DefaultBasemapTiles();
}

public sealed class ConfiguredApiPreviewAddress(Uri apiBase) : IConsolePreviewAddress
{
    public string? LayerStyle(string? environmentId, string publicationId)
    {
        if (string.IsNullOrWhiteSpace(publicationId) || string.IsNullOrWhiteSpace(environmentId) || !IsUsableBase)
        {
            return null;
        }

        return new Uri(apiBase, $"api/styles/{Uri.EscapeDataString(publicationId)}.json").AbsoluteUri;
    }

    public string? DefaultBasemapTiles() =>
        IsUsableBase ? new Uri(apiBase, "api/v1/admin/server/basemap/tiles/").AbsoluteUri + "{z}/{x}/{y}" : null;

    private bool IsUsableBase =>
        apiBase.IsAbsoluteUri
        && apiBase.UserInfo.Length == 0
        && apiBase.Query.Length == 0
        && apiBase.Fragment.Length == 0
        && apiBase.AbsolutePath.EndsWith('/');
}
