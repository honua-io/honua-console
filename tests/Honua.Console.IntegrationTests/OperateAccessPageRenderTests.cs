using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateAccessPageRenderTests
{
    private static readonly Guid BuiltInViewerRoleId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CustomGisTeamRoleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void RolesOverview_WhenBindingMissing_RendersNotBoundSurface()
    {
        var client = new FakeAdminAccessClient
        {
            RolesResult = AdminRoleListResult.Unbound("Configure Honua:Server:BaseUrl to manage roles on honua-server.")
        };

        var page = RenderRoles(client);

        page.WaitForAssertion(
            () => Assert.Contains("Missing binding", page.Find("h2").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("data-roles-table", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-rbac-retry]"));
    }

    [Theory]
    [InlineData("Missing permission")]
    [InlineData("Unsupported")]
    public void RolesAndMembers_UnboundOrNonRetryableFailures_RenderAccurateTitleWithoutRetry(string state)
    {
        var client = new FakeAdminAccessClient
        {
            RolesResult = new AdminRoleListResult { Bound = false, Succeeded = false, State = state, Detail = "Operator-friendly detail." },
            UsersResult = new AdminUserListResult { Bound = false, Succeeded = false, State = state, Detail = "Operator-friendly detail." }
        };

        var roles = RenderRoles(client);
        roles.WaitForAssertion(() => Assert.Contains(state, roles.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.Empty(roles.FindAll("[data-rbac-retry]"));

        var members = RenderMembers(client);
        members.WaitForAssertion(() => Assert.Contains(state, members.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.Empty(members.FindAll("[data-rbac-retry]"));
    }

    [Theory]
    [InlineData("Unavailable")]
    [InlineData("Throttled")]
    public void RolesAndMembers_TransientFailures_RenderErrorWithRetry(string state)
    {
        var client = new FakeAdminAccessClient
        {
            RolesResult = AdminRoleListResult.Failed(state, "Operator-friendly detail."),
            UsersResult = AdminUserListResult.Failed(state, "Operator-friendly detail.")
        };

        var roles = RenderRoles(client);
        roles.WaitForAssertion(() => Assert.Contains(state, roles.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.Single(roles.FindAll("[data-rbac-retry]"));

        var members = RenderMembers(client);
        members.WaitForAssertion(() => Assert.Contains(state, members.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.Single(members.FindAll("[data-rbac-retry]"));
    }

    [Fact]
    public void RolesOverview_Loaded_RendersBuiltInAndCustomRolesAndGrantBuilder()
    {
        var client = SampleClient();

        var page = RenderRoles(client);

        page.WaitForAssertion(
            () => Assert.NotEmpty(page.FindAll("[data-roles-table]")),
            TimeSpan.FromSeconds(5));

        Assert.Contains("1 built-in · 1 custom", page.Markup, StringComparison.Ordinal);
        Assert.NotNull(page.Find("[data-role-row='viewer']"));
        Assert.NotNull(page.Find("[data-role-row='gis-team']"));
        Assert.Equal("builtin", page.Find("[data-role-row='viewer'] [data-rbac-role-kind]").GetAttribute("data-rbac-role-kind"));
        Assert.Equal("custom", page.Find("[data-role-row='gis-team'] [data-rbac-role-kind]").GetAttribute("data-rbac-role-kind"));

        var customRole = page.Find("[data-rbac-custom-role]");
        Assert.False(customRole.HasAttribute("disabled"));
        customRole.Click();
        Assert.NotNull(page.Find("[data-role-editor]"));
        Assert.NotNull(page.Find("[data-role-grant-builder]"));
    }

    [Fact]
    public void Members_WhenBindingMissing_RendersNotBoundSurface()
    {
        var client = new FakeAdminAccessClient
        {
            UsersResult = AdminUserListResult.Unbound("Configure Honua:Server:BaseUrl to manage users on honua-server.")
        };

        var page = RenderMembers(client);

        page.WaitForAssertion(
            () => Assert.Contains("Missing binding", page.Find("h2").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("data-users-table", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-rbac-retry]"));
    }

    [Fact]
    public void Members_Loaded_RendersRosterCountsFiltersAndActions()
    {
        var client = SampleClient();

        var page = RenderMembers(client);

        page.WaitForAssertion(
            () => Assert.NotEmpty(page.FindAll("[data-users-table]")),
            TimeSpan.FromSeconds(5));

        Assert.Contains("2 active · 1 inactive", page.Markup, StringComparison.Ordinal);
        Assert.NotNull(page.Find("[data-user-row='jamie']"));
        Assert.NotNull(page.Find("[data-user-row='k.tan']"));
        Assert.NotNull(page.Find("[data-user-row='archived.user']"));
        Assert.Empty(page.FindAll("[data-user-create-modal]"));

        page.Find("[data-users-filter-status]").Change("inactive");
        Assert.Single(page.FindAll("[data-user-row]"));
        Assert.NotNull(page.Find("[data-user-row='archived.user']"));
    }

    [Fact]
    public void Members_OpenCreateModal_ActivatesFocusTrapAndDismissesOnEscape()
    {
        var client = SampleClient();
        using var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        var overlayModule = ctx.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath);
        overlayModule.SetupVoid("activate", _ => true);
        overlayModule.SetupVoid("deactivate", _ => true);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IAdminAccessClient>(client);

        var page = ctx.Render<OperateAccessMembersPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-users-add-open]")), TimeSpan.FromSeconds(5));
        page.Find("[data-users-add-open]").Click();

        var modal = page.Find("[data-user-create-modal]");
        Assert.Equal("dialog", modal.GetAttribute("role"));
        Assert.Single(overlayModule.Invocations, invocation => invocation.Identifier == "activate");

        modal.KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(page.FindAll("[data-user-create-modal]"));
        Assert.Single(overlayModule.Invocations, invocation => invocation.Identifier == "deactivate");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AccessRollout_PreservesLoadedViewsAndActions(bool enabled)
    {
        var options = new ConsoleV4Options { Enabled = enabled };
        var roles = RenderRoles(SampleClient(), options);
        roles.WaitForAssertion(() => Assert.NotEmpty(roles.FindAll("[data-rbac-matrix]")));
        Assert.Single(roles.FindAll(".console-page-heading-v4"));
        Assert.Single(roles.FindAll(".console-metric-tile"));
        Assert.Single(roles.FindAll("nav[aria-label='Access settings']"));
        Assert.Equal("/operate/access", roles.Find("nav[aria-label='Access settings'] [aria-current='page']").GetAttribute("href"));
        Assert.Equal("2", roles.Find(".console-metric-value").TextContent.Trim());
        CapturePreview(roles, "roles", options);

        roles.Find("[data-rbac-custom-role]").Click();
        Assert.NotNull(roles.Find("[data-rbac-create-form]"));
        CapturePreview(roles, "roles-create", options);

        var members = RenderMembers(SampleClient(), options);
        members.WaitForAssertion(() => Assert.NotEmpty(members.FindAll("[data-rbac-members-table]")));
        Assert.Single(members.FindAll(".console-page-heading-v4"));
        Assert.Single(members.FindAll(".console-metric-tile"));
        Assert.Single(members.FindAll("nav[aria-label='Access settings']"));
        Assert.Equal("/operate/access/members", members.Find("nav[aria-label='Access settings'] [aria-current='page']").GetAttribute("href"));
        Assert.Equal("3", members.Find(".console-metric-value").TextContent.Trim());
        CapturePreview(members, "users", options);

        members.Find("[data-users-add-open]").Click();
        Assert.NotNull(members.Find("[data-user-create-modal]"));
        CapturePreview(members, "users-create", options);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AccessRollout_PreservesMissingBinding(bool enabled)
    {
        var options = new ConsoleV4Options { Enabled = enabled };
        var roles = RenderRoles(null, options);
        roles.WaitForAssertion(() => Assert.Contains("Missing binding", roles.Markup, StringComparison.Ordinal));
        CapturePreview(roles, "roles-unbound", options);

        var members = RenderMembers(null, options);
        members.WaitForAssertion(() => Assert.Contains("Missing binding", members.Markup, StringComparison.Ordinal));
        CapturePreview(members, "users-unbound", options);
    }

    private static void CapturePreview<T>(IRenderedComponent<T> page, string name, ConsoleV4Options options)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        CatalogAdminPreview.Capture($"access-{name}-{(options.Enabled ? "v4" : "legacy")}",
            $"<div class=\"console-shell\" {(options.Enabled ? "data-console-v4=\"true\"" : string.Empty)}>{page.Markup}</div>");

    private static IRenderedComponent<OperateAccessRolesPage> RenderRoles(FakeAdminAccessClient? client, ConsoleV4Options? options = null)
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(options ?? new ConsoleV4Options { Enabled = true });
        if (client is not null) ctx.Services.AddSingleton<IAdminAccessClient>(client);
        return ctx.Render<OperateAccessRolesPage>();
    }

    private static IRenderedComponent<OperateAccessMembersPage> RenderMembers(FakeAdminAccessClient? client, ConsoleV4Options? options = null)
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(options ?? new ConsoleV4Options { Enabled = true });
        if (client is not null) ctx.Services.AddSingleton<IAdminAccessClient>(client);
        return ctx.Render<OperateAccessMembersPage>();
    }

    private static FakeAdminAccessClient SampleClient() => new()
    {
        RolesResult = new AdminRoleListResult
        {
            Bound = true,
            Succeeded = true,
            Roles =
            [
                new AdminRoleSummary
                {
                    RoleId = BuiltInViewerRoleId,
                    Name = "viewer",
                    Description = "Read-only viewer",
                    IsBuiltIn = true,
                    Permissions = [new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "query" }]
                },
                new AdminRoleSummary
                {
                    RoleId = CustomGisTeamRoleId,
                    Name = "gis-team",
                    Description = "GIS editors",
                    IsBuiltIn = false,
                    Permissions =
                    [
                        new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "query" },
                        new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "update" }
                    ]
                }
            ]
        },
        UsersResult = new AdminUserListResult
        {
            Bound = true,
            Succeeded = true,
            TotalCount = 3,
            Users =
            [
                new AdminUserSummary { UserId = "jamie", DisplayName = "Jamie Reyes", Email = "jamie@example.gov", ProvisioningSource = "local", IsActive = true, Roles = ["admin"] },
                new AdminUserSummary { UserId = "k.tan", DisplayName = "Kai Tan", Email = "k.tan@example.gov", ProvisioningSource = "oidc", IsActive = true, Roles = ["gis-team"] },
                new AdminUserSummary { UserId = "archived.user", DisplayName = "Archived User", Email = "old@example.gov", ProvisioningSource = "local", IsActive = false, Roles = ["viewer"] }
            ]
        }
    };

    private sealed class FakeAdminAccessClient : IAdminAccessClient
    {
        public AdminUserListResult UsersResult { get; set; } = new() { Bound = true, Succeeded = true, Users = [] };
        public AdminRoleListResult RolesResult { get; set; } = new() { Bound = true, Succeeded = true, Roles = [] };

        public Task<AdminUserListResult> ListUsersAsync(string? source = null, string? role = null, bool? isActive = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(UsersResult);

        public Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(CreateAdminUserRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = request.Username, DisplayName = request.DisplayName ?? request.Username, Roles = request.Roles }));

        public Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(string userId, IReadOnlyList<string> roles, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = userId, DisplayName = userId, Roles = roles }));

        public Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(string userId, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = userId, DisplayName = userId }));

        public Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<bool>.Ok(true));

        public Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminEffectivePermissions>.Ok(new AdminEffectivePermissions { UserId = userId, Roles = ["viewer"] }));

        public Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(RolesResult);

        public Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(string name, string? description, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(new AdminRoleSummary { RoleId = Guid.NewGuid(), Name = name, Description = description }));

        public Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(Guid roleId, string name, string? description, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(new AdminRoleSummary { RoleId = roleId, Name = name, Description = description }));

        public Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<bool>.Ok(true));

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok([]));

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(Guid roleId, IReadOnlyList<AdminPermissionGrant> permissions, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(permissions));
    }
}
