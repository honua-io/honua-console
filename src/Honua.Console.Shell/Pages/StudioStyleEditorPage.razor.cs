using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioStyleEditorPage
{
    private bool _catalogLoaded;

    protected override async Task OnInitializedAsync()
    {
        var catalog = await StyleData.GetStyleCatalogAsync(_observations.Token);
        if (_disposed) return;
        _catalog = catalog;
        _catalogLoaded = true;
    }

    private sealed record Review(string StyleId, HonuaOgcStyleEncoding Mode, string EntityTag, string ContentHash, string ImpactHash, string Authority, long ObservationEpoch);

    private Review? CurrentReview => CanEditShared && _impact is { } impact && _entityTag is { } etag && _authorityBinding is { } authority
        ? new(_loadedStyleId, _loadedMode, etag, impact.ContentHash, impact.ImpactHash, authority, _observationEpoch) : null;
}
