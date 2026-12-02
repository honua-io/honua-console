using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class UsersRolesAndServiceAccessTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    private static readonly Guid ViewerRoleId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid EditorRoleId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    // ---- HttpAdminAccessClient contract tests ----

    [Fact]
    public async Task HttpAdminAccessClient_UsersCrudAndEffectivePermissionsMatchServerContract()
    {
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();
        var http = CreateHttpClient(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add((req.Method, req.RequestUri!.PathAndQuery, body));

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/api/v1/admin/users")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "success": true,
                  "data": {
                    "users": [
                      {
                        "userId": "alice",
                        "displayName": "Alice GIS",
                        "email": "alice@example.org",
                        "provisioningSource": "local",
                        "isActive": true,
                        "roles": ["viewer"],
                        "createdAt": "2026-12-01T00:00:00Z",
                        "updatedAt": "2026-12-01T01:00:00Z"
                      }
                    ],
                    "totalCount": 1
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/api/v1/admin/users")
            {
                return JsonResponse(HttpStatusCode.Created, """
                {
                  "success": true,
                  "data": {
                    "userId": "bob",
                    "displayName": "Bob Mapper",
                    "email": "bob@example.org",
                    "provisioningSource": "local",
                    "isActive": true,
                    "roles": ["editor"]
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Put && req.RequestUri.AbsolutePath == "/api/v1/admin/users/bob/roles")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "success": true,
                  "data": {
                    "userId": "bob",
                    "displayName": "Bob Mapper",
                    "provisioningSource": "local",
                    "isActive": true,
                    "roles": ["viewer", "editor"]
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Put && req.RequestUri.AbsolutePath == "/api/v1/admin/users/bob/password")
            {
                return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"userId":"bob","displayName":"Bob Mapper","roles":["editor"]}}""");
            }

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/api/v1/admin/users/bob/effective-permissions")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "success": true,
                  "data": {
                    "userId": "bob",
                    "roles": ["editor"],
                    "permissions": [
                      { "service": "maui", "layer": "parcels", "operation": "update" }
                    ],
                    "resolvedAt": "2026-12-01T02:00:00Z"
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri.AbsolutePath == "/api/v1/admin/users/bob")
            {
                return JsonResponse(HttpStatusCode.OK, """{"success":true,"message":"User deprovisioned"}""");
            }

            return JsonResponse(HttpStatusCode.NotFound, "{}");
        });

        var client = new HttpAdminAccessClient(http);

        var listed = await client.ListUsersAsync(source: "local", role: "viewer", isActive: true);
        Assert.True(listed.Succeeded);
        var alice = Assert.Single(listed.Users);
        Assert.Equal("alice", alice.UserId);
        Assert.Contains("source=local", requests[0].Path, StringComparison.Ordinal);

        var created = await client.CreateUserAsync(new CreateAdminUserRequest
        {
            Username = "bob",
            DisplayName = "Bob Mapper",
            Email = "bob@example.org",
            Password = "super-secret-password",
            Roles = ["editor"],
        });
        Assert.True(created.Succeeded);
        Assert.Equal("bob", created.Data?.UserId);
        using (var createDoc = JsonDocument.Parse(requests[1].Body!))
        {
            Assert.Equal("bob", createDoc.RootElement.GetProperty("username").GetString());
            Assert.Equal("super-secret-password", createDoc.RootElement.GetProperty("password").GetString());
            Assert.Equal("editor", createDoc.RootElement.GetProperty("roles")[0].GetString());
        }

        var updatedRoles = await client.UpdateUserRolesAsync("bob", ["viewer", "editor"]);
        Assert.True(updatedRoles.Succeeded);
        Assert.Equal(2, updatedRoles.Data?.Roles.Count);

        var resetPwd = await client.ResetUserPasswordAsync("bob", "new-strong-password");
        Assert.True(resetPwd.Succeeded);

        var effective = await client.GetUserEffectivePermissionsAsync("bob");
        Assert.True(effective.Succeeded);
        var grant = Assert.Single(effective.Data!.Permissions);
        Assert.Equal("maui", grant.Service);
        Assert.Equal("parcels", grant.Layer);
        Assert.Equal("update", grant.Operation);

        var deleted = await client.DeprovisionUserAsync("bob");
        Assert.True(deleted.Succeeded);
    }

    [Fact]
    public async Task HttpAdminAccessClient_CreateUserOnOlderServer405_ReturnsUnsupportedGracefully()
    {
        var http = CreateHttpClient(_ => JsonResponse(HttpStatusCode.MethodNotAllowed, """{"title":"Method Not Allowed"}"""));
        var client = new HttpAdminAccessClient(http);

        var result = await client.CreateUserAsync(new CreateAdminUserRequest
        {
            Username = "bob",
            Password = "password123",
            Roles = ["viewer"],
        });

        Assert.False(result.Succeeded);
        Assert.True(result.Unsupported);
        Assert.Contains("not supported", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HttpAdminAccessClient_RolesAndPermissionsMatchServerContract()
    {
        var bodies = new Dictionary<string, string>();
        var http = CreateHttpClient(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            if (body is not null) bodies[$"{req.Method} {req.RequestUri!.AbsolutePath}"] = body;

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/admin/roles")
            {
                return JsonResponse(HttpStatusCode.OK, $$$"""
                {
                  "success": true,
                  "data": [
                    {
                      "roleId": "{{{ViewerRoleId}}}",
                      "name": "viewer",
                      "description": "Read-only",
                      "isBuiltIn": true,
                      "permissions": [
                        { "service": "*", "layer": "*", "operation": "query" }
                      ]
                    }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/v1/admin/roles")
            {
                return JsonResponse(HttpStatusCode.Created, $$$"""
                {
                  "success": true,
                  "data": {
                    "roleId": "{{{EditorRoleId}}}",
                    "name": "maui-editor",
                    "description": "Edits Maui",
                    "isBuiltIn": false,
                    "permissions": []
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == $"/api/v1/admin/roles/{EditorRoleId:D}/permissions")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "success": true,
                  "data": [
                    { "service": "maui", "layer": "parcels", "operation": "insert" },
                    { "service": "maui", "layer": "parcels", "operation": "update" }
                  ]
                }
                """);
            }

            return JsonResponse(HttpStatusCode.OK, """{"success":true}""");
        });

        var client = new HttpAdminAccessClient(http);

        var roles = await client.ListRolesAsync();
        Assert.True(roles.Succeeded);
        var viewer = Assert.Single(roles.Roles);
        Assert.True(viewer.IsBuiltIn);
        Assert.Single(viewer.Permissions);

        var created = await client.CreateRoleAsync("maui-editor", "Edits Maui");
        Assert.True(created.Succeeded);
        Assert.Equal(EditorRoleId, created.Data!.RoleId);

        var perms = await client.SetRolePermissionsAsync(EditorRoleId,
        [
            new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "insert" },
            new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "update" },
        ]);
        Assert.True(perms.Succeeded);
        Assert.Equal(2, perms.Data!.Count);

        var putKey = $"PUT /api/v1/admin/roles/{EditorRoleId:D}/permissions";
        Assert.Contains("\"operation\":\"insert\"", bodies[putKey], StringComparison.Ordinal);
        Assert.Contains("\"operation\":\"update\"", bodies[putKey], StringComparison.Ordinal);
    }

    // ---- OperateAccessMembersPage bUnit tests ----

    [Fact]
    public void UsersPage_RendersRealUsersFiltersAndCrudModals_WithoutDeadButtons()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var access = new FakeAdminAccessClient();
        ctx.Services.AddSingleton<IAdminAccessClient>(access);

        var cut = ctx.Render<OperateAccessMembersPage>();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-users-table]")));

        // Verify dead fake buttons are completely gone.
        Assert.DoesNotContain("Send invite", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Save as template", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Export CSV", cut.Markup, StringComparison.OrdinalIgnoreCase);

        // Live search filters rows.
        Assert.Equal(2, cut.FindAll("[data-user-row]").Count);
        cut.Find("[data-users-search]").Input("alice");
        Assert.Single(cut.FindAll("[data-user-row]"));
        cut.Find("[data-users-clear-filters]").Click();
        Assert.Equal(2, cut.FindAll("[data-user-row]").Count);

        // Open "+ Add user" modal and create a local user.
        cut.Find("[data-users-add-open]").Click();
        Assert.NotNull(cut.Find("[data-user-create-modal]"));
        cut.Find("[data-user-create-username]").Input("charlie");
        cut.Find("[data-user-create-displayname]").Input("Charlie Field");
        cut.Find("[data-user-create-password]").Input("secure-pass-2026");
        cut.Find("[data-user-create-role='editor']").Change(true);
        cut.Find("[data-user-create-modal] form").Submit();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("[data-user-row]").Count));
        Assert.Equal("charlie", access.CreatedUsers.Single().Username);

        // Edit roles for alice.
        cut.Find("[data-user-edit-roles='alice']").Click();
        Assert.NotNull(cut.Find("[data-user-roles-modal]"));
        cut.Find("[data-user-edit-role-option='editor']").Change(true);
        cut.Find("[data-user-roles-modal] form").Submit();
        cut.WaitForAssertion(() => Assert.Single(access.RoleUpdates));
        Assert.Contains("editor", access.RoleUpdates[0].Roles);

        // Inspect effective permissions drawer for alice.
        cut.Find("[data-user-effective-perms='alice']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-user-permissions-table]")));
        Assert.Contains("parcels", cut.Find("[data-user-permissions-table]").TextContent, StringComparison.Ordinal);
    }

    // ---- OperateAccessRolesPage bUnit tests ----

    [Fact]
    public void RolesPage_ClonesBuiltInRoleAndAddsCanonicalGranularGrants()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var access = new FakeAdminAccessClient();
        ctx.Services.AddSingleton<IAdminAccessClient>(access);

        var cut = ctx.Render<OperateAccessRolesPage>();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-roles-table]")));

        // Clone built-in viewer role.
        cut.Find($"[data-role-clone='{ViewerRoleId}']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-role-editor]")));
        Assert.Equal("viewer-custom", cut.Find("[data-role-name]").GetAttribute("value"));

        // Add granular insert + update grants using canonical AuthorizationOperation wire names.
        cut.Find("[data-grant-op='insert']").Change(true);
        cut.Find("[data-grant-op='update']").Change(true);
        cut.Find("[data-grant-add]").Click();

        // Save cloned role + permissions.
        cut.Find("[data-role-save]").Click();
        cut.WaitForAssertion(() => Assert.Single(access.CreatedRoles));
        Assert.Equal("viewer-custom", access.CreatedRoles[0].Name);
        var savedGrants = Assert.Single(access.SavedPermissions).Permissions;
        Assert.Contains(savedGrants, g => g.Operation == "query");
        Assert.Contains(savedGrants, g => g.Operation == "insert");
        Assert.Contains(savedGrants, g => g.Operation == "update");
    }

    // ---- OperateServiceDetailPage bUnit tests ----

    [Fact]
    public void ServiceDetailPage_UsesRoleMultiSelectPickerHidesUnsupportedMapServerAndHasCopyButtons()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IAdminAccessClient>(new FakeAdminAccessClient());

        var service = new OperateServiceDetail(
            "maui",
            "Maui GIS",
            "FeatureServer, OgcFeatures",
            "Running",
            "honua-server",
            [new OperateServiceLayer(5, "Parcels", "Polygon", "conn-1-layer-5", "parcels")],
            [],
            [new OperateServiceEndpoint("FeatureServer", "https://honua.test/rest/services/maui/FeatureServer", "Enabled")]);

        var serviceConfig = new FakeServiceConfigurationOperation();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new SingleServiceDataSource(service));
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(serviceConfig);

        var cut = ctx.Render<OperateServiceDetailPage>(p => p.Add(x => x.ServiceName, "maui"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-allowed-roles-picker]")));

        // Dead MapServer unsupported card is hidden when MapServer is null.
        Assert.Empty(cut.FindAll("[data-mapserver-unsupported]"));

        // Copy URL button exists for endpoints with URLs.
        Assert.NotNull(cut.Find("[data-copy-endpoint-url='FeatureServer']"));

        // General & Metadata tab hosts Administration/Folder/Metadata cleanly inside tabs.
        Assert.NotNull(cut.Find("#service-general-panel"));

        // Toggle role checkbox in Role Multi-Select Picker + add custom role -> save sends exact role arrays.
        cut.Find("[data-allowed-role-option='editor']").Change(true);
        cut.Find("[data-allowed-write-role-option='editor']").Change(true);
        cut.Find("[data-allowed-roles-custom]").Input("gis-analyst");
        cut.Find("[data-allowed-roles-add]").Click();
        cut.Find("[data-save-access]").Click();

        cut.WaitForAssertion(() => Assert.Single(serviceConfig.SavedAccessPolicies));
        var saved = serviceConfig.SavedAccessPolicies[0];
        Assert.Contains("editor", saved.AllowedRoles);
        Assert.Contains("gis-analyst", saved.AllowedRoles);
        Assert.Contains("editor", saved.AllowedWriteRoles);
    }

    // ---- AuthSignInPage multi-user sign-in bUnit tests ----

    [Fact]
    public async Task AuthSignInPage_AllowsEditingUsernameAndForwardsUsernameAndPassword()
    {
        await using var ctx = new BunitContext();
        var profileStore = new InMemoryConsoleEnvironmentProfileStore(
        [
            new ConsoleEnvironmentProfile
            {
                Id = "prod",
                DisplayName = "Local Honua",
                ServerBaseUri = BaseAddress,
            }
        ], activeProfileId: "prod");

        var browserAuth = new RecordingBrowserAuthentication();
        ctx.Services.AddSingleton<IConsoleEnvironmentProfileStore>(profileStore);
        ctx.Services.AddSingleton<IConsoleAccountSessionStore>(new InMemoryConsoleAccountSessionStore());
        ctx.Services.AddSingleton<IConsoleBrowserAuthentication>(browserAuth);

        var cut = ctx.Render<AuthSignInPage>();
        var usernameInput = cut.Find("[data-signin-username]");

        Assert.Equal("admin", usernameInput.GetAttribute("value"));
        Assert.False(usernameInput.HasAttribute("readonly"));

        usernameInput.Change("alice");
        cut.Find("input[type=password]").Change("alice-secret-2026");
        await cut.Find("form").SubmitAsync();

        Assert.Equal("alice", browserAuth.LastUsername);
        Assert.Equal("alice-secret-2026", browserAuth.LastPassword);
    }

    // ---- Helpers & Fakes ----

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new StubHandler(responder)) { BaseAddress = BaseAddress };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class RecordingBrowserAuthentication : IConsoleBrowserAuthentication
    {
        public bool SupportsPasswordSignIn => true;
        public string? LastUsername { get; private set; }
        public string? LastPassword { get; private set; }

        public Task<Uri?> SignOutAsync(CancellationToken cancellationToken = default) => Task.FromResult<Uri?>(null);

        public Task SignInAsync(string password, CancellationToken cancellationToken = default) =>
            SignInAsync("admin", password, cancellationToken);

        public Task SignInAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            LastUsername = username;
            LastPassword = password;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdminAccessClient : IAdminAccessClient
    {
        private readonly List<AdminUserSummary> _users =
        [
            new()
            {
                UserId = "alice",
                DisplayName = "Alice GIS",
                Email = "alice@example.org",
                ProvisioningSource = "local",
                IsActive = true,
                Roles = ["viewer"],
                UpdatedAt = DateTimeOffset.UtcNow,
            },
            new()
            {
                UserId = "bob",
                DisplayName = "Bob Analyst",
                Email = "bob@example.org",
                ProvisioningSource = "oidc",
                IsActive = false,
                Roles = ["editor"],
                UpdatedAt = DateTimeOffset.UtcNow,
            },
        ];

        private readonly List<AdminRoleSummary> _roles =
        [
            new()
            {
                RoleId = ViewerRoleId,
                Name = "viewer",
                Description = "Built-in read-only role",
                IsBuiltIn = true,
                Permissions = [new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "query" }],
            },
            new()
            {
                RoleId = EditorRoleId,
                Name = "editor",
                Description = "Custom editor role",
                IsBuiltIn = false,
                Permissions = [new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "update" }],
            },
        ];

        public List<CreateAdminUserRequest> CreatedUsers { get; } = [];
        public List<(string UserId, IReadOnlyList<string> Roles)> RoleUpdates { get; } = [];
        public List<AdminRoleSummary> CreatedRoles { get; } = [];
        public List<(Guid RoleId, IReadOnlyList<AdminPermissionGrant> Permissions)> SavedPermissions { get; } = [];

        public Task<AdminUserListResult> ListUsersAsync(string? source = null, string? role = null, bool? isActive = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminUserListResult { Bound = true, Succeeded = true, Users = _users.ToArray(), TotalCount = _users.Count });

        public Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(CreateAdminUserRequest request, CancellationToken cancellationToken = default)
        {
            CreatedUsers.Add(request);
            var created = new AdminUserSummary
            {
                UserId = request.Username,
                DisplayName = request.DisplayName ?? request.Username,
                Email = request.Email,
                ProvisioningSource = "local",
                IsActive = true,
                Roles = request.Roles,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            _users.Add(created);
            return Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(created, $"Created user '{created.UserId}'."));
        }

        public Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(string userId, IReadOnlyList<string> roles, CancellationToken cancellationToken = default)
        {
            RoleUpdates.Add((userId, roles));
            var idx = _users.FindIndex(u => u.UserId == userId);
            if (idx >= 0) _users[idx] = _users[idx] with { Roles = roles };
            return Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(_users[Math.Max(idx, 0)], "Updated roles."));
        }

        public Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(string userId, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Ok(_users.First(u => u.UserId == userId), "Password updated."));

        public Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(string userId, CancellationToken cancellationToken = default)
        {
            _users.RemoveAll(u => u.UserId == userId);
            return Task.FromResult(AdminAccessOperationResult<bool>.Ok(true, "Removed user."));
        }

        public Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<AdminEffectivePermissions>.Ok(new AdminEffectivePermissions
            {
                UserId = userId,
                Roles = ["viewer"],
                Permissions = [new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "query" }],
                ResolvedAt = DateTimeOffset.UtcNow,
            }));

        public Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminRoleListResult { Bound = true, Succeeded = true, Roles = _roles.ToArray() });

        public Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(string name, string? description, CancellationToken cancellationToken = default)
        {
            var created = new AdminRoleSummary { RoleId = Guid.NewGuid(), Name = name, Description = description, IsBuiltIn = false, Permissions = [] };
            _roles.Add(created);
            CreatedRoles.Add(created);
            return Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(created));
        }

        public Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(Guid roleId, string name, string? description, CancellationToken cancellationToken = default)
        {
            var idx = _roles.FindIndex(r => r.RoleId == roleId);
            if (idx >= 0) _roles[idx] = _roles[idx] with { Name = name, Description = description };
            return Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Ok(_roles[Math.Max(idx, 0)]));
        }

        public Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(Guid roleId, CancellationToken cancellationToken = default)
        {
            _roles.RemoveAll(r => r.RoleId == roleId);
            return Task.FromResult(AdminAccessOperationResult<bool>.Ok(true));
        }

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(
                _roles.FirstOrDefault(r => r.RoleId == roleId)?.Permissions ?? []));

        public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(Guid roleId, IReadOnlyList<AdminPermissionGrant> permissions, CancellationToken cancellationToken = default)
        {
            SavedPermissions.Add((roleId, permissions));
            var idx = _roles.FindIndex(r => r.RoleId == roleId);
            if (idx >= 0) _roles[idx] = _roles[idx] with { Permissions = permissions };
            return Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(permissions));
        }
    }

    private sealed class SingleServiceDataSource(OperateServiceDetail service) : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], [service], [], []));

        public Task<OperateServicesView> GetServiceViewAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateServicesView([service], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(service);
    }

    private sealed class FakeServiceConfigurationOperation : IServiceConfigurationOperation
    {
        public List<ServiceAccessPolicyCommand> SavedAccessPolicies { get; } = [];

        public Task<ServiceSettingsView> GetSettingsAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceSettingsView
            {
                Bound = true,
                ServiceName = serviceName,
                EnabledProtocols = ["FeatureServer", "OgcFeatures"],
                AvailableProtocols = ["FeatureServer", "OgcFeatures", "MapServer"],
                AllowAnonymous = false,
                AllowAnonymousWrite = false,
                AllowedRoles = ["viewer"],
                AllowedWriteRoles = [],
                MapServer = null,
            });

        public Task<ServiceConfigurationResult> SetLayerEnabledAsync(ServiceLayerEnableCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceConfigurationResult { Succeeded = true, State = "Updated", Detail = "Layer updated." });

        public Task<ServiceConfigurationResult> UpdateProtocolsAsync(ServiceProtocolsCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceConfigurationResult { Succeeded = true, State = "Updated", Detail = "Protocols saved." });

        public Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(ServiceAccessPolicyCommand command, CancellationToken cancellationToken = default)
        {
            SavedAccessPolicies.Add(command);
            return Task.FromResult(new ServiceConfigurationResult { Succeeded = true, State = "Updated", Detail = "Access policy saved." });
        }

        public Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(ServiceMapServerSettingsCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceConfigurationResult { Succeeded = false, State = "Unsupported", Detail = "Unsupported." });
    }
}
