using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateIdentityProvidersPage
{
    private sealed record ProviderCheck
    {
        public required DateTimeOffset At { get; init; }
        public required bool Reachable { get; init; }
    }

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private IHonuaAdminOperateClient? _client;
    private ConsoleConfirmDialog? _confirm;
    private IReadOnlyList<AdminOidcProviderResponse> _providers = [];
    private AdminIdentityProvidersResponse? _configured;
    private HonuaAdminEndpointIssue? _configuredIssue;
    private readonly Dictionary<Guid, ProviderCheck> _checks = [];
    private IReadOnlyList<AdminSettingsRevisionResponse> _revisions = [];
    private AdminOidcProviderResponse? _revisionsProvider;
    private AdminOidcProviderTestResponse? _testResult;
    private HonuaAdminEndpointIssue? _readIssue;
    private HonuaAdminEndpointIssue? _issue;
    private string? _statusMessage;

    private bool _loading;
    private bool _busy;
    private bool _showForm;
    private AdminOidcProviderResponse? _editing;
    private string _formName = string.Empty;
    private string _formType = "entra-id";
    private string _formAuthority = string.Empty;
    private string _formClientId = string.Empty;
    private string _formClientSecret = string.Empty;
    private bool _formEnabled = true;

    protected override async Task OnInitializedAsync()
    {
        _client = Services.GetService<IHonuaAdminOperateClient>();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_client is null)
        {
            _readIssue = new("Unsupported", "OIDC providers", "No Honua server connection is configured for identity provider management.");
            return;
        }

        _loading = _busy = true;
        _readIssue = _issue = null;
        try
        {
            var result = await _client.ListOidcProviderConfigsAsync();
            _readIssue = result.Issue;
            _providers = result.Data ?? [];
            await LoadConfiguredProvidersAsync(_client);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _readIssue = new("Unavailable", "OIDC providers", "The server could not be reached. Try refreshing.");
        }
        finally
        {
            _loading = _busy = false;
        }
    }

    private async Task LoadConfiguredProvidersAsync(IHonuaAdminOperateClient client)
    {
        var result = await client.ListIdentityProvidersAsync();
        _configuredIssue = result.Issue;
        _configured = result.Data is not { } status ? null : new()
        {
            Enabled = status.Enabled,
            // The server also lists providers added in Console here, without a callback path of their own.
            Providers = (status.Providers ?? []).Where(provider => provider.CallbackPath is not null
                && (provider.Enabled || provider.IsConfigurationValid)).ToArray()
        };
    }

    private void StartCreate()
    {
        _editing = null;
        _formName = _formAuthority = _formClientId = _formClientSecret = string.Empty;
        _formType = "entra-id";
        _formEnabled = true;
        _showForm = true;
        _issue = null;
        _statusMessage = null;
    }

    private void StartEdit(AdminOidcProviderResponse provider)
    {
        _editing = provider;
        _formName = provider.Name;
        _formType = provider.ProviderType;
        _formAuthority = provider.Authority;
        _formClientId = provider.ClientId;
        _formClientSecret = string.Empty;
        _formEnabled = provider.Enabled;
        _showForm = true;
        _issue = null;
        _statusMessage = null;
    }

    private void CancelForm() => _showForm = false;

    private async Task SaveAsync()
    {
        if (_client is null || _busy) return;
        if (string.IsNullOrWhiteSpace(_formName) || string.IsNullOrWhiteSpace(_formAuthority) || string.IsNullOrWhiteSpace(_formClientId))
        {
            _issue = new("Invalid request", "OIDC providers", "Name, Authority URL, and Client ID are required.");
            return;
        }

        var changes = _editing is { } original ? ChangesTo(original) : null;
        if (changes is { Name: null, Authority: null, ClientId: null, ClientSecret: null, Enabled: null })
        {
            _showForm = false;
            _issue = null;
            _statusMessage = $"Nothing changed in identity provider '{_formName}', so nothing was saved.";
            return;
        }

        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = _editing is { } edited
                ? await _client.UpdateOidcProviderAsync(edited.ProviderId, changes!)
                : await _client.CreateOidcProviderAsync(NewProvider());
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } saved) ShowSaved(saved);
        }
        finally
        {
            _busy = false;
        }
    }

    private void ShowSaved(AdminOidcProviderResponse saved)
    {
        _checks.Remove(saved.ProviderId);
        _providers = _editing is null
            ? [saved, .. _providers]
            : _providers.Select(p => p.ProviderId == saved.ProviderId ? saved : p).ToArray();
        _showForm = false;
        _statusMessage = _editing is null
            ? $"Added identity provider '{saved.Name}'."
            : $"Updated identity provider '{saved.Name}'.";
    }

    private CreateAdminOidcProviderRequest NewProvider() => new()
    {
        Name = _formName.Trim(),
        ProviderType = _formType,
        Authority = _formAuthority.Trim(),
        ClientId = _formClientId.Trim(),
        ClientSecret = TypedSecret,
        Enabled = _formEnabled,
    };

    // The server keeps a field left out, so a change made elsewhere to another field stands.
    private UpdateAdminOidcProviderRequest ChangesTo(AdminOidcProviderResponse original) => new()
    {
        Name = ChangedFrom(original.Name, _formName),
        Authority = ChangedFrom(original.Authority, _formAuthority),
        ClientId = ChangedFrom(original.ClientId, _formClientId),
        ClientSecret = TypedSecret,
        Enabled = _formEnabled == original.Enabled ? null : _formEnabled,
    };

    private string? TypedSecret => string.IsNullOrWhiteSpace(_formClientSecret) ? null : _formClientSecret;

    private static string? ChangedFrom(string original, string typed) =>
        string.Equals(original, typed.Trim(), StringComparison.Ordinal) ? null : typed.Trim();

    private async Task TestProviderAsync(AdminOidcProviderResponse provider)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _testResult = null;
        try
        {
            var result = await _client.TestOidcProviderAsync(provider.ProviderId);
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } tested)
            {
                _testResult = tested;
                _checks[provider.ProviderId] = new() { At = tested.TestedAt, Reachable = tested.IsReachable };
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private ProviderCheck? LastCheck(AdminOidcProviderResponse provider) =>
        _checks.TryGetValue(provider.ProviderId, out var check) ? check
            : provider.LastHealthCheck is { } at ? new() { At = at, Reachable = provider.IsHealthy }
            : null;

    private async Task LoadRevisionsAsync(AdminOidcProviderResponse provider)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        try
        {
            var result = await _client.ListOidcProviderRevisionsAsync(provider.ProviderId);
            _issue = result.Issue;
            if (result.Issue is null)
            {
                _revisionsProvider = provider;
                _revisions = result.Data ?? [];
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void CloseRevisions()
    {
        _revisionsProvider = null;
        _revisions = [];
    }

    private void ConfirmUndo()
    {
        if (_revisionsProvider is not { } provider || _revisions.Count == 0 || _busy) return;
        var latestRevisionId = _revisions.Max(r => r.RevisionId);
        var undo = EventCallback.Factory.Create(this, () => UndoLatestAsync(provider.ProviderId, latestRevisionId));
        _confirm?.Open(
            $"Undo latest change to {provider.Name}?",
            () => undo.InvokeAsync(),
            $"Restores '{provider.Name}' to the revision prior to #{latestRevisionId}.",
            confirmLabel: "Undo change");
    }

    private async Task UndoLatestAsync(Guid providerId, long expectedRevisionId)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.UndoOidcProviderChangeAsync(
                providerId,
                new UndoAdminSettingsChangeRequest { ExpectedRevisionId = expectedRevisionId });
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } restored)
            {
                _checks.Remove(providerId);
                _statusMessage = $"Undid latest change (created revision #{restored.RevisionId}).";
                var refreshed = await _client.ListOidcProviderConfigsAsync();
                if (refreshed.Data is not null) _providers = refreshed.Data;
                var revRefreshed = await _client.ListOidcProviderRevisionsAsync(providerId);
                if (revRefreshed.Data is not null) _revisions = revRefreshed.Data;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void ConfirmDelete(AdminOidcProviderResponse provider)
    {
        if (_busy) return;
        var del = EventCallback.Factory.Create(this, () => DeleteProviderAsync(provider));
        _confirm?.Open(
            $"Delete {provider.Name}?",
            () => del.InvokeAsync(),
            "Users relying on this identity provider will no longer be able to sign in with it.",
            confirmLabel: "Delete provider");
    }

    private async Task DeleteProviderAsync(AdminOidcProviderResponse provider)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.DeleteOidcProviderAsync(provider.ProviderId);
            _issue = result.Issue;
            if (result.Issue is null)
            {
                _providers = _providers.Where(p => p.ProviderId != provider.ProviderId).ToArray();
                if (_revisionsProvider?.ProviderId == provider.ProviderId) CloseRevisions();
                _statusMessage = $"Deleted identity provider '{provider.Name}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static OperateSectionStatus MapStatus(HonuaAdminEndpointIssue issue) => issue.State switch
    {
        "Missing permission" => OperateSectionStatus.Forbidden,
        _ when Enum.TryParse<OperateSectionStatus>(issue.State, out var parsed) => parsed,
        _ => OperateSectionStatus.Unavailable,
    };

    private static string FormatProviderType(string providerType) => providerType.ToLowerInvariant() switch
    {
        "entra-id" or "azure-ad" or "azuread" => "Microsoft Entra ID",
        "okta" => "Okta",
        "auth0" => "Auth0",
        "keycloak" => "Keycloak",
        "generic" => "Generic OIDC",
        _ => providerType,
    };
}
