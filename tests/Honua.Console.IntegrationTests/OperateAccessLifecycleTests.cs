using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateAccessLifecycleTests
{
    private static readonly Guid CustomRoleId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void RolesNavigationPreservesEnvironment()
    {
        using var context = Context(true);
        Navigate(context, "/operate/access?environment=env%20west");
        var links = context.Render<OperateAccessRolesPage>().FindAll(".rbac-navigation a");

        Assert.Equal(new[] { "/operate/access/members?environment=env%20west", "/operate/access?environment=env%20west" },
            links.Select(link => link.GetAttribute("href")));
        Assert.Equal(1, context.Services.GetRequiredService<DeferredAdminAccessClient>().RoleListCalls);
    }

    [Fact]
    public void MembersNavigationPreservesEnvironment()
    {
        using var context = Context(true);
        Navigate(context, "/operate/access/members?environment=env%20west");
        var links = context.Render<OperateAccessMembersPage>().FindAll(".rbac-navigation a");

        Assert.Equal(new[] { "/operate/access/members?environment=env%20west", "/operate/access?environment=env%20west" },
            links.Select(link => link.GetAttribute("href")));
        Assert.Equal(1, context.Services.GetRequiredService<DeferredAdminAccessClient>().UserListCalls);
    }

    [Fact]
    public void RolesRetiredWorkspaceQueryRefusesTheDefaultEnvironment()
    {
        using var context = Context(true);
        Navigate(context, "/operate/access?Workspace=prod");
        var markup = context.Render<OperateAccessRolesPage>().Markup;

        Assert.Contains("out of date", markup, StringComparison.Ordinal);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Assert.Equal(0, client.RoleListCalls);
        Assert.Equal(0, client.UserListCalls);
    }

    [Fact]
    public void MembersRetiredWorkspaceQueryRefusesTheDefaultEnvironment()
    {
        using var context = Context(true);
        Navigate(context, "/operate/access/members?workspace=prod");
        var markup = context.Render<OperateAccessMembersPage>().Markup;

        Assert.Contains("out of date", markup, StringComparison.Ordinal);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Assert.Equal(0, client.RoleListCalls);
        Assert.Equal(0, client.UserListCalls);
    }

    [Fact]
    public async Task Roles_RetiredLinkDropsEditorAndInFlightCreate()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var created = new TaskCompletionSource<AdminAccessOperationResult<AdminRoleSummary>>();
        client.CreateRole = (_, _) => created.Task;
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "draft-role");
        var pending = page.Find("[data-role-save]").ClickAsync(new());

        Navigate(context, "/operate/access?workspace=prod");
        created.SetResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(Role("draft-role")));
        await pending;

        page.WaitForAssertion(() => Assert.Contains("out of date", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll("[data-role-editor]"));
        Assert.Equal(1, client.RoleListCalls);
    }

    [Fact]
    public async Task Members_RetiredLinkIgnoresInFlightRoster()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var pendingUsers = new TaskCompletionSource<AdminUserListResult>();
        client.ListUsers = () => pendingUsers.Task;
        Navigate(context, "/operate/access/members?environment=first");
        var page = context.Render<OperateAccessMembersPage>();

        Navigate(context, "/operate/access/members?Workspace=kept");
        pendingUsers.SetResult(Users("first"));

        page.WaitForAssertion(() => Assert.Contains("out of date", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("first user", page.Markup, StringComparison.Ordinal);
        Assert.Equal(1, client.UserListCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Roles_IgnoreListFromPreviousEnvironment(bool v4)
    {
        using var context = Context(v4);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var oldLoad = new TaskCompletionSource<AdminRoleListResult>();
        var calls = 0;
        client.ListRoles = () => ++calls == 1 ? oldLoad.Task : Task.FromResult(Roles("second"));
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        Navigate(context, "/operate/access?environment=second");
        page.WaitForAssertion(() => Assert.Contains("second-role", page.Markup));

        await page.InvokeAsync(() => oldLoad.SetResult(Roles("first")));

        page.WaitForAssertion(() => Assert.Contains("second-role", page.Markup));
        Assert.DoesNotContain("first-role", page.Markup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Members_IgnoreRosterFromPreviousEnvironment(bool v4)
    {
        using var context = Context(v4);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var oldLoad = new TaskCompletionSource<AdminUserListResult>();
        var calls = 0;
        client.ListUsers = () => ++calls == 1 ? oldLoad.Task : Task.FromResult(Users("second"));
        Navigate(context, "/operate/access/members?environment=first");
        var page = context.Render<OperateAccessMembersPage>();
        Navigate(context, "/operate/access/members?environment=second");
        page.WaitForAssertion(() => Assert.Contains("second user", page.Markup));

        await page.InvokeAsync(() => oldLoad.SetResult(Users("first")));

        page.WaitForAssertion(() => Assert.Contains("second user", page.Markup));
        Assert.DoesNotContain("first user", page.Markup);
    }

    [Fact]
    public void Roles_ConfirmingPreviousEnvironmentRoleDoesNotDeleteInCurrentEnvironment()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        page.Find("[data-rbac-delete-role]").Click();
        Navigate(context, "/operate/access?environment=second");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-console-confirm-accept]")));

        Assert.Empty(client.DeletedRoleIds);
    }

    [Fact]
    public async Task Roles_PendingCreationLocksDraftAndKeepsInputOnFailure()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var created = new TaskCompletionSource<AdminAccessOperationResult<AdminRoleSummary>>();
        client.CreateRole = (_, _) => created.Task;
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "original-role");
        var pending = page.Find("[data-role-save]").ClickAsync(new());

        Assert.True(page.Find("[data-rbac-custom-role]").HasAttribute("disabled"));
        Assert.True(page.Find("[data-rbac-new-role-name]").HasAttribute("disabled"));
        await page.InvokeAsync(() => created.SetResult(AdminAccessOperationResult<AdminRoleSummary>.Fail("Rejected", "Try again")));
        await pending;

        Assert.Equal("original-role", page.Find("[data-rbac-new-role-name]").GetAttribute("value"));
        Assert.False(page.Find("[data-rbac-new-role-name]").HasAttribute("disabled"));
        Assert.Contains("Try again", page.Find("[data-role-editor-error]").TextContent);
    }

    [Fact]
    public async Task Roles_PreviousCreationCannotCloseNewEnvironmentDraft()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var created = new TaskCompletionSource<AdminAccessOperationResult<AdminRoleSummary>>();
        client.CreateRole = (_, _) => created.Task;
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "first-draft");
        var pending = page.Find("[data-role-save]").ClickAsync(new());
        Navigate(context, "/operate/access?environment=second");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-role-editor]")));
        OpenRoleDraft(page, "second-draft");

        await page.InvokeAsync(() => created.SetResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(Role("first-draft"))));
        await pending;

        Assert.Equal("second-draft", page.Find("[data-rbac-new-role-name]").GetAttribute("value"));
        Assert.Equal(2, client.RoleListCalls);
    }

    [Fact]
    public async Task Roles_CurrentCreationReloadsAndClosesDraft()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "new-custom-role");
        await page.Find("[data-role-save]").ClickAsync(new());

        Assert.Empty(page.FindAll("[data-role-editor]"));
        Assert.Equal(2, client.RoleListCalls);
    }

    [Fact]
    public void Roles_CurrentConfirmationDeletesRoleAndReloads()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        page.Find("[data-rbac-delete-role]").Click();
        page.Find("[data-console-confirm-accept]").Click();

        page.WaitForAssertion(() => Assert.Equal([CustomRoleId], client.DeletedRoleIds));
        Assert.Equal(2, client.RoleListCalls);
    }

    [Fact]
    public async Task Roles_DisposedPendingCreationDoesNotReload()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        var created = new TaskCompletionSource<AdminAccessOperationResult<AdminRoleSummary>>();
        client.CreateRole = (_, _) => created.Task;
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "draft-role");
        var pending = page.Find("[data-role-save]").ClickAsync(new());
        await context.DisposeComponentsAsync();
        created.SetResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(Role("draft-role")));
        await pending;

        Assert.Equal(1, client.RoleListCalls);
    }

    [Fact]
    public async Task Roles_NewDraftSendsAddedPermissionGrants()
    {
        using var context = Context(true);
        var client = context.Services.GetRequiredService<DeferredAdminAccessClient>();
        Navigate(context, "/operate/access?environment=first");
        var page = context.Render<OperateAccessRolesPage>();
        OpenRoleDraft(page, "field-crew");
        page.Find("[data-role-preset='readonly']").Click();
        await page.Find("[data-role-save]").ClickAsync(new());

        Assert.NotEmpty(client.LastSetPermissions);
        Assert.Contains(client.LastSetPermissions, grant => grant.Operation == "query");
    }

    private static void OpenRoleDraft(IRenderedComponent<OperateAccessRolesPage> page, string name)
    {
        page.Find("[data-rbac-custom-role]").Click();
        page.Find("[data-rbac-new-role-name]").Input(name);
    }

    private static void Navigate(BunitContext context, string uri) =>
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(uri);

    private static BunitContext Context(bool v4)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = v4 });
        context.Services.AddSingleton<DeferredAdminAccessClient>();
        context.Services.AddSingleton<IAdminAccessClient>(services => services.GetRequiredService<DeferredAdminAccessClient>());
        return context;
    }

    private static AdminRoleSummary Role(string name) => new()
    {
        RoleId = CustomRoleId,
        Name = name,
        IsBuiltIn = false,
        Permissions = [new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "query" }]
    };

    private static AdminRoleListResult Roles(string prefix) => new()
    {
        Bound = true,
        Succeeded = true,
        Roles = [Role($"{prefix}-role")]
    };

    private static AdminUserListResult Users(string prefix) => new()
    {
        Bound = true,
        Succeeded = true,
        TotalCount = 1,
        Users = [new AdminUserSummary { UserId = $"{prefix}-user", DisplayName = $"{prefix} user", Email = $"{prefix}@example.gov", Roles = ["viewer"] }]
    };

    private sealed class DeferredAdminAccessClient : IAdminAccessClient
    {
        public Func<Task<AdminRoleListResult>> ListRoles { get; set; } = () => Task.FromResult(Roles("first"));
        public Func<Task<AdminUserListResult>> ListUsers { get; set; } = () => Task.FromResult(Users("first"));
        public Func<string, string?, Task<AdminAccessOperationResult<AdminRoleSummary>>> CreateRole { get; set; } =
            (name, desc) => Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(new AdminRoleSummary { RoleId = CustomRoleId, Name = name, Description = desc }));

        public int RoleListCalls { get; private set; }
        public int UserListCalls { get; private set; }
        public List<Guid> DeletedRoleIds { get; } = [];
        public IReadOnlyList<AdminPermissionGrant> LastSetPermissions { get; private set; } = [];

        public Task<AdminUserListResult> ListUsersAsync(string? source = null, string? role = null, bool? isActive = null, CancellationToken cancellationToken = default)
        {
            UserListCalls++;
            return ListUsers();
        }

        public Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(CreateAdminUserRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = request.Username, DisplayName = request.DisplayName ?? request.Username }));

        public Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(string userId, IReadOnlyList<string> roles, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = userId, DisplayName = userId, Roles = roles }));

        public Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(string userId, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(new AdminUserSummary { UserId = userId, DisplayName = userId }));

        public Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<bool>.Ok(true));

        public Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminEffectivePermissions>.Ok(new AdminEffectivePermissions { UserId = userId }));

        public Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default)
        {
            RoleListCalls++;
            return ListRoles();
        }

        public Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(string name, string? description, CancellationToken cancellationToken = default) =>
            CreateRole(name, description);

        public Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(Guid roleId, string name, string? description, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(new AdminRoleSummary { RoleId = roleId, Name = name, Description = description }));

        public Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(Guid roleId, CancellationToken cancellationToken = default)
        {
            DeletedRoleIds.Add(roleId);
            return Task.FromResult(AdminAccessOperationResult<bool>.Ok(true));
        }

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok([]));

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(Guid roleId, IReadOnlyList<AdminPermissionGrant> permissions, CancellationToken cancellationToken = default)
        {
            LastSetPermissions = permissions;
            return Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(permissions));
        }
    }
}
