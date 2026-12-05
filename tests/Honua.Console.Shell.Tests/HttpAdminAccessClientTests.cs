using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class HttpAdminAccessClientTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");
    private static readonly Uri PrefixedBaseAddress = new("https://honua.test/honua/");
    private static readonly Guid ViewerRoleId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid EditorRoleId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    [Fact]
    public async Task ListAndCreateUsers_PreserveConfiguredApiPathPrefix()
    {
        var requests = new List<(HttpMethod Method, string PathAndQuery, string? Body)>();
        var client = new HttpAdminAccessClient(CreateHttpClient(PrefixedBaseAddress, req => RecordUserRequest(req, requests)));

        var listed = await client.ListUsersAsync(new AdminUserQuery { Source = "local", Role = "viewer", IsActive = true });
        Assert.True(listed.Succeeded);
        Assert.Equal("alice", Assert.Single(listed.Users).UserId);
        Assert.StartsWith("/honua/api/v1/admin/users?source=local", requests[0].PathAndQuery, StringComparison.Ordinal);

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
        Assert.Equal("/honua/api/v1/admin/users", requests[1].PathAndQuery);
        using var doc = JsonDocument.Parse(requests[1].Body!);
        Assert.Equal("bob", doc.RootElement.GetProperty("username").GetString());
        Assert.Equal("editor", doc.RootElement.GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task UserRolesPasswordEffectivePermissionsAndDelete_MatchServerContract()
    {
        var requests = new List<(HttpMethod Method, string PathAndQuery, string? Body)>();
        var client = new HttpAdminAccessClient(CreateHttpClient(PrefixedBaseAddress, req => RecordUserRequest(req, requests)));

        var rolesResult = await client.UpdateUserRolesAsync("bob", ["viewer", "editor"]);
        Assert.True(rolesResult.Succeeded);
        Assert.Equal(2, rolesResult.Data?.Roles.Count);
        Assert.Equal("/honua/api/v1/admin/users/bob/roles", requests[0].PathAndQuery);

        var pwdResult = await client.ResetUserPasswordAsync("bob", "new-strong-password");
        Assert.True(pwdResult.Succeeded);
        Assert.Equal("/honua/api/v1/admin/users/bob/password", requests[1].PathAndQuery);

        var effective = await client.GetUserEffectivePermissionsAsync("bob");
        Assert.True(effective.Succeeded);
        var grant = Assert.Single(effective.Data!.Permissions);
        Assert.Equal(("maui", "parcels", "update"), (grant.Service, grant.Layer, grant.Operation));
        Assert.Equal("/honua/api/v1/admin/users/bob/effective-permissions", requests[2].PathAndQuery);

        var deleted = await client.DeprovisionUserAsync("bob");
        Assert.True(deleted.Succeeded);
        Assert.Equal("/honua/api/v1/admin/users/bob", requests[3].PathAndQuery);
    }

    [Fact]
    public async Task CreateUserOnOlderServer405_ReturnsUnsupportedGracefully()
    {
        var client = new HttpAdminAccessClient(CreateHttpClient(BaseAddress,
            _ => JsonResponse(HttpStatusCode.MethodNotAllowed, """{"title":"Method Not Allowed"}""")));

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
    public async Task RolesAndPermissions_PreservePrefixAndSendCanonicalOperations()
    {
        var bodies = new Dictionary<string, string>();
        var client = new HttpAdminAccessClient(CreateHttpClient(PrefixedBaseAddress, req => RecordRoleRequest(req, bodies)));

        var roles = await client.ListRolesAsync();
        Assert.True(roles.Succeeded);
        Assert.True(Assert.Single(roles.Roles).IsBuiltIn);

        var created = await client.CreateRoleAsync("maui-editor", "Edits Maui");
        Assert.True(created.Succeeded);
        Assert.Equal(EditorRoleId, created.Data!.RoleId);

        var updated = await client.UpdateRoleAsync(new AdminRoleUpdateRequest
        {
            RoleId = EditorRoleId,
            Name = "maui-editor-v2",
            Description = "Updated",
        });
        Assert.True(updated.Succeeded);

        var perms = await client.SetRolePermissionsAsync(EditorRoleId,
        [
            new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "insert" },
            new AdminPermissionGrant { Service = "maui", Layer = "parcels", Operation = "update" },
        ]);
        Assert.True(perms.Succeeded);
        Assert.Equal(2, perms.Data!.Count);

        var putKey = $"PUT /honua/api/v1/admin/roles/{EditorRoleId:D}/permissions";
        Assert.Contains("\"operation\":\"insert\"", bodies[putKey], StringComparison.Ordinal);
        Assert.Contains("\"operation\":\"update\"", bodies[putKey], StringComparison.Ordinal);
    }

    private static HttpResponseMessage RecordUserRequest(
        HttpRequestMessage req,
        List<(HttpMethod Method, string PathAndQuery, string? Body)> requests)
    {
        var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
        requests.Add((req.Method, req.RequestUri!.PathAndQuery, body));
        var path = req.RequestUri.AbsolutePath;

        if (req.Method == HttpMethod.Get && path.EndsWith("/api/v1/admin/users", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"users":[{"userId":"alice","displayName":"Alice GIS","email":"alice@example.org","provisioningSource":"local","isActive":true,"roles":["viewer"]}],"totalCount":1}}""");
        }

        if (req.Method == HttpMethod.Post && path.EndsWith("/api/v1/admin/users", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.Created, """{"success":true,"data":{"userId":"bob","displayName":"Bob Mapper","email":"bob@example.org","provisioningSource":"local","isActive":true,"roles":["editor"]}}""");
        }

        if (req.Method == HttpMethod.Put && path.EndsWith("/roles", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"userId":"bob","displayName":"Bob Mapper","provisioningSource":"local","isActive":true,"roles":["viewer","editor"]}}""");
        }

        if (req.Method == HttpMethod.Put && path.EndsWith("/password", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"userId":"bob","displayName":"Bob Mapper","roles":["editor"]}}""");
        }

        if (req.Method == HttpMethod.Get && path.EndsWith("/effective-permissions", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"userId":"bob","roles":["editor"],"permissions":[{"service":"maui","layer":"parcels","operation":"update"}]}}""");
        }

        return JsonResponse(HttpStatusCode.OK, """{"success":true,"message":"User deprovisioned"}""");
    }

    private static HttpResponseMessage RecordRoleRequest(HttpRequestMessage req, Dictionary<string, string> bodies)
    {
        var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
        if (body is not null) bodies[$"{req.Method} {req.RequestUri!.AbsolutePath}"] = body;
        var path = req.RequestUri!.AbsolutePath;

        if (req.Method == HttpMethod.Get && path.EndsWith("/api/v1/admin/roles", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, $$$"""{"success":true,"data":[{"roleId":"{{{ViewerRoleId}}}","name":"viewer","description":"Read-only","isBuiltIn":true,"permissions":[{"service":"*","layer":"*","operation":"query"}]}]}""");
        }

        if (req.Method == HttpMethod.Post && path.EndsWith("/api/v1/admin/roles", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.Created, $$$"""{"success":true,"data":{"roleId":"{{{EditorRoleId}}}","name":"maui-editor","description":"Edits Maui","isBuiltIn":false,"permissions":[]}}""");
        }

        if (req.Method == HttpMethod.Put && path.EndsWith($"/{EditorRoleId:D}", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, $$$"""{"success":true,"data":{"roleId":"{{{EditorRoleId}}}","name":"maui-editor-v2","description":"Updated","isBuiltIn":false,"permissions":[]}}""");
        }

        if (req.Method == HttpMethod.Put && path.EndsWith("/permissions", StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":[{"service":"maui","layer":"parcels","operation":"insert"},{"service":"maui","layer":"parcels","operation":"update"}]}""");
        }

        return JsonResponse(HttpStatusCode.OK, """{"success":true}""");
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttpClient(Uri baseAddress, Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new StubHandler(responder)) { BaseAddress = baseAddress };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
