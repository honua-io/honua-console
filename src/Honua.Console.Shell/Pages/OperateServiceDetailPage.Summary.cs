using System.Globalization;
using Honua.Console.Shell.Layout;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

// v4 service header and Administration values (mockup 03), derived from the reads the page already makes.
public partial class OperateServiceDetailPage
{
    private const string SettingsNotRead = "Not available: service settings were not read";
    private ElementReference _protocolsPanel;
    private ElementReference _accessPanel;
    private ElementReference _limitsPanel;
    private ElementReference _generalPanel;
    private ElementReference _folderEditor;
    private ElementReference _metadataEditor;
    private ElementReference? _focusPanel;

    // The served path the endpoint URLs use; an unresolved Folder is marked rather than shown as the root.
    private string ServicePath => _service?.DisplayPath ?? ServiceName;

    // Endpoints are built from the enabled protocols only; ServiceType carries a placeholder when there are none.
    private int ProtocolCount => _settings.Bound ? _settings.EnabledProtocols.Count : _service?.Endpoints.Count ?? 0;

    // Without a settings read, an empty endpoint list may mean the protocols were not reported, not that there are none.
    private bool ProtocolsReported => _settings.Bound || ProtocolCount > 0;

    private string ProtocolSummary => ProtocolsReported
        ? ConsolePublicationTreeContext.FormatCount(ProtocolCount, "protocol") : "protocols not reported";

    // DisplayName falls back to the description when a service has no title; never show it twice.
    private string? ServiceDescription => _service?.Description is { } description
        && !string.Equals(description, _service.DisplayName, StringComparison.Ordinal) ? description : null;

    private IReadOnlyList<ServiceConnection> Connections => _service is null ? [] : _service.Layers
        .Where(layer => !string.IsNullOrWhiteSpace(layer.ConnectionId) && !string.IsNullOrWhiteSpace(layer.ConnectionName))
        .Select(layer => new ServiceConnection(layer.ConnectionId!, layer.ConnectionName!))
        .Distinct()
        .ToArray();

    // A service without layers is deleted from the connection the service itself reports.
    private string? DeletionConnectionId => Connections switch
    {
        [var connection] => connection.Id,
        [] => _service?.ConnectionId,
        _ => null
    };

    private CatalogDeletionSubject ServiceDeletion => new("service", _service!.DisplayName, "/operate/services")
    {
        Target = DeletionConnectionId is { } connectionId ? ConsoleCatalogDeletionTarget.Service(connectionId, _service.Name) : null,
        UnavailableReason = Connections.Count == 0
            ? "Neither this service nor its layers report a connection, so Console cannot tell which connection to delete it from."
            : "This service has layers on more than one connection, so Console cannot tell which connection to delete it from."
    };

    private string? AccessSummary => _settings switch
    {
        { Bound: false } => null,
        { HasAccessPolicy: false } => "no service policy",
        { AllowAnonymousWrite: true } => $"{AnonymousReading} · anonymous editing on",
        _ => AnonymousReading,
    };

    private string AnonymousReading => $"anonymous reading {ServiceReadAccess.AnonymousReading(_settings)}";

    private string AccessDetail => _settings switch
    {
        { Bound: false } => SettingsNotRead,
        { HasAccessPolicy: false } => ServiceReadAccess.NoServicePolicy,
        _ => string.Join(" · ", ServiceReadAccess.PolicyValues(_settings)),
    };

    private string RenderLimits
    {
        get
        {
            if (!_settings.Bound) return SettingsNotRead;
            if (_settings.MapServer is not { } mapServer) return "Not reported";
            var parts = new List<string>();
            if (mapServer.MaxImageWidth is { } width && mapServer.MaxImageHeight is { } height)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{width} × {height} px"));
            if (mapServer.MaxFeaturesPerLayer is { } features)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{features:N0} features per layer"));
            return parts.Count == 0 ? "Not reported" : string.Join(" · ", parts);
        }
    }

    // Switching tabs from below the tab strip moves focus to the opened panel, so keyboard users keep their place.
    private void OpenTab(string tabId)
    {
        _selectedTab = tabId;
        _focusPanel = tabId switch
        {
            "service-protocols-tab" => _protocolsPanel,
            "service-access-tab" => _accessPanel,
            "service-limits-tab" => _limitsPanel,
            "service-general-tab" => _generalPanel,
            _ => null
        };
    }

    // Same-page fragment links scroll but do not move focus in Blazor; move it to the target as well.
    private void FocusSection(ElementReference target) => _focusPanel = target;

    // In-page anchors must carry the current path: a bare "#id" resolves against <base href> and leaves the page.
    private string SectionHref(string id)
    {
        var uri = Navigation.Uri;
        var hash = uri.IndexOf('#', StringComparison.Ordinal);
        return (hash < 0 ? uri : uri[..hash]) + "#" + id;
    }

    private sealed record ServiceConnection(string Id, string Name);
}
