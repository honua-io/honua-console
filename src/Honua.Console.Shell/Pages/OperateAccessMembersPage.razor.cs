using System.Security.Claims;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateAccessMembersPage
{
    private TeamMembershipView? _membership;
    private RbacCapabilityState? _bindingState;
    private string? _signedInIdentity;
    private bool _retiredEnvironmentLink;
    private bool _loading = true;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "environment")]
    private string? Environment { get; set; }

    private string EnvironmentId => string.IsNullOrWhiteSpace(Environment) ? "current" : Environment!;

    private string AccessHref(string path) => string.IsNullOrWhiteSpace(Environment)
        ? path
        : $"{path}?environment={Uri.EscapeDataString(Environment!)}";

    private string? _environmentId;
    private int _generation;
    private bool _disposed;

    private bool IsCurrent(int generation) => !_disposed && generation == _generation;

    protected override async Task OnParametersSetAsync()
    {
        if (ConsoleRetiredEnvironmentQuery.HasRetiredKey(Navigation.Uri))
        {
            _retiredEnvironmentLink = true;
            _loading = false;
            _membership = null;
            _bindingState = null;
            _environmentId = null;
            _generation++;
            return;
        }

        _retiredEnvironmentLink = false;
        if (string.Equals(_environmentId, EnvironmentId, StringComparison.Ordinal)) return;
        _environmentId = EnvironmentId;
        await LoadEnvironmentAsync();
    }

    private Task RetryAsync() => LoadEnvironmentAsync();

    private async Task LoadEnvironmentAsync()
    {
        var generation = ++_generation;
        var environment = _environmentId ?? EnvironmentId;
        ResetEnvironment();
        var load = await RbacData.LoadMembershipAsync(environment);
        if (!IsCurrent(generation)) return;
        _signedInIdentity = await ResolveSignedInIdentityAsync();
        if (!IsCurrent(generation)) return;
        _membership = load.Membership;
        _bindingState = load.CapabilityStates.FirstOrDefault();
        _loading = false;
    }

    private async Task<string?> ResolveSignedInIdentityAsync()
    {
        if (Services.GetService<AuthenticationStateProvider>() is not { } authProvider)
        {
            return null;
        }

        try
        {
            var state = await authProvider.GetAuthenticationStateAsync();
            var user = state.User;
            if (user.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            return user.FindFirst(ClaimTypes.Email)?.Value
                ?? user.FindFirst("email")?.Value
                ?? user.FindFirst("preferred_username")?.Value
                ?? user.Identity.Name
                ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? user.FindFirst("sub")?.Value;
        }
        catch
        {
            return null;
        }
    }

    private void ResetEnvironment()
    {
        _loading = true;
        _bindingState = null;
        _membership = null;
    }

    public void Dispose()
    {
        _disposed = true;
        _generation++;
    }
}
