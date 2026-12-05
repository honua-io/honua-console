using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateOAuthClientsPage
{
    private sealed record GrantTypeOption(string Value, string Label);

    private static readonly IReadOnlyList<GrantTypeOption> StandardGrantTypes =
    [
        new("client_credentials", "Client Credentials"),
        new("authorization_code", "Authorization Code"),
        new("refresh_token", "Refresh Token"),
    ];

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private IHonuaAdminOperateClient? _client;
    private ConsoleConfirmDialog? _confirm;
    private IReadOnlyList<AdminOAuthClientResponse> _clients = [];
    private AdminOAuthClientSecretResponse? _createdSecret;
    private HonuaAdminEndpointIssue? _readIssue;
    private HonuaAdminEndpointIssue? _issue;
    private string? _statusMessage;

    private bool _loading;
    private bool _busy;

    private string _name = string.Empty;
    private string _clientType = "confidential";
    private string _expiryPreset = "never";
    private readonly HashSet<string> _selectedGrantTypes = new(StringComparer.OrdinalIgnoreCase) { "client_credentials" };
    private readonly HashSet<string> _selectedScopes = new(StringComparer.OrdinalIgnoreCase) { "honua.mcp.discover", "honua.mcp.read" };
    private readonly List<string> _redirectUris = [];
    private string _redirectUriInput = string.Empty;
    private string _customScopeInput = string.Empty;

    private IReadOnlyList<string> CustomScopes => _selectedScopes
        .Where(scope => !AdminOperatorScopeCatalog.SupportedScopes.Any(s => string.Equals(s.Scope, scope, StringComparison.OrdinalIgnoreCase)))
        .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    protected override async Task OnInitializedAsync()
    {
        _client = Services.GetService<IHonuaAdminOperateClient>();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_client is null)
        {
            _readIssue = new("Unsupported", "OAuth2 clients", "No Honua server connection is configured for OAuth2 client management.");
            return;
        }

        _loading = _busy = true;
        _readIssue = _issue = null;
        try
        {
            var result = await _client.ListOAuthClientsAsync();
            _readIssue = result.Issue;
            _clients = result.Data ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _readIssue = new("Unavailable", "OAuth2 clients", "The server could not be reached. Try refreshing.");
        }
        finally
        {
            _loading = _busy = false;
        }
    }

    private void ToggleGrantType(string grant, ChangeEventArgs args)
    {
        if (args.Value is bool enabled && enabled) _selectedGrantTypes.Add(grant);
        else _selectedGrantTypes.Remove(grant);
    }

    private void ToggleScope(string scope, ChangeEventArgs args)
    {
        if (args.Value is bool enabled && enabled) _selectedScopes.Add(scope);
        else _selectedScopes.Remove(scope);
    }

    private void SelectReadOnlyScopes()
    {
        _selectedScopes.Clear();
        _selectedScopes.Add("honua.mcp.discover");
        _selectedScopes.Add("honua.mcp.read");
    }

    private void SelectAllScopes()
    {
        foreach (var item in AdminOperatorScopeCatalog.SupportedScopes)
        {
            _selectedScopes.Add(item.Scope);
        }
    }

    private void ClearScopes() => _selectedScopes.Clear();

    private void AddCustomScope()
    {
        var value = _customScopeInput.Trim();
        if (value.Length > 0) _selectedScopes.Add(value);
        _customScopeInput = string.Empty;
    }

    private void AddRedirectUri()
    {
        var value = _redirectUriInput.Trim();
        if (value.Length > 0 && !_redirectUris.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _redirectUris.Add(value);
        }

        _redirectUriInput = string.Empty;
    }

    private void DismissSecret() => _createdSecret = null;

    private async Task CreateAsync()
    {
        if (_client is null || _busy) return;
        if (ValidateCreateRequest() is { } validationError)
        {
            _issue = validationError;
            return;
        }

        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.CreateOAuthClientAsync(BuildCreateRequest());
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } created)
            {
                _clients = [created.Client, .. _clients];
                _createdSecret = created;
                _name = _redirectUriInput = _customScopeInput = string.Empty;
                _redirectUris.Clear();
                _statusMessage = $"Registered OAuth2 client '{created.Client.Name}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private HonuaAdminEndpointIssue? ValidateCreateRequest()
    {
        if (string.IsNullOrWhiteSpace(_name)) return new("Invalid request", "OAuth2 clients", "Enter a client name.");
        if (_selectedGrantTypes.Count == 0) return new("Invalid request", "OAuth2 clients", "Select at least one allowed grant type.");
        if (_selectedScopes.Count == 0) return new("Invalid request", "OAuth2 clients", "Select at least one allowed scope.");
        return null;
    }

    private CreateAdminOAuthClientRequest BuildCreateRequest()
    {
        DateTimeOffset? expiresAt = _expiryPreset switch
        {
            "30d" => DateTimeOffset.UtcNow.AddDays(30),
            "90d" => DateTimeOffset.UtcNow.AddDays(90),
            "365d" => DateTimeOffset.UtcNow.AddDays(365),
            _ => null,
        };
        return new CreateAdminOAuthClientRequest
        {
            Name = _name.Trim(),
            ClientType = _clientType,
            AllowedGrantTypes = _selectedGrantTypes.ToArray(),
            RedirectUris = _redirectUris.ToArray(),
            AllowedScopes = _selectedScopes.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            ExpiresAt = expiresAt,
        };
    }

    private void ConfirmDelete(AdminOAuthClientResponse item)
    {
        if (_busy) return;
        var del = EventCallback.Factory.Create(this, () => DeleteClientAsync(item));
        _confirm?.Open(
            $"Delete OAuth2 client {item.Name}?",
            () => del.InvokeAsync(),
            "Applications using this client ID will no longer be able to obtain tokens.",
            confirmLabel: "Delete client");
    }

    private async Task DeleteClientAsync(AdminOAuthClientResponse item)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.DeleteOAuthClientAsync(item.Id);
            _issue = result.Issue;
            if (result.Issue is null)
            {
                _clients = _clients.Where(c => c.Id != item.Id).ToArray();
                _statusMessage = $"Deleted OAuth2 client '{item.Name}'.";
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
}
