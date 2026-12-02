using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class SecurityAndApiKeysTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    // ── ApiKeyPermissionBuilder ──────────────────────────────────────────────

    [Fact]
    public void ApiKeyPermissionBuilder_PresetsCheckboxesAndScopeBuilderEnforceNoWildcardOnWrite()
    {
        IReadOnlyList<string> perms = [];
        var kind = "standard";
        IReadOnlyList<OperateServiceDetail> catalog =
        [
            new OperateServiceDetail("parcels", "Parcels", "FeatureServer", "Running", "honua-server",
                [new OperateServiceLayer(5, "tax_lots", "Polygon", "conn-1-layer-5", "public.tax_lots")], [], [])
        ];

        using var ctx = new BunitContext();
        var builder = ctx.Render<ApiKeyPermissionBuilder>(p => p
            .Add(c => c.Permissions, perms)
            .Add(c => c.PermissionsChanged, next => { perms = next; })
            .Add(c => c.KeyKind, kind)
            .Add(c => c.KeyKindChanged, next => { kind = next; })
            .Add(c => c.Services, catalog));

        // AI Agent preset sets ops:read, ops:propose and flips kind to agent.
        builder.Find("[data-apikey-preset='ai-agent']").Click();
        Assert.Equal("agent", kind);
        Assert.Contains("ops:read", perms);
        Assert.Contains("ops:propose", perms);

        // Re-render with updated parameters so component reflects controlled values.
        builder.Render(p => p
            .Add(c => c.Permissions, perms)
            .Add(c => c.PermissionsChanged, next => { perms = next; })
            .Add(c => c.KeyKind, kind)
            .Add(c => c.KeyKindChanged, next => { kind = next; })
            .Add(c => c.Services, catalog));

        // Checkbox toggle adds admin:approve.
        builder.Find("[data-apikey-grant='admin:approve']").Change(true);
        Assert.Contains("admin:approve", perms);

        // Resource Scope Builder: write with custom wildcard is rejected.
        builder.Find("[data-scope-action]").Change("write");
        builder.Find("[data-scope-service]").Change("__custom__");
        builder.Find("[data-scope-service-custom]").Input("parcels*");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("Wildcards", builder.Find("[data-scope-error]").TextContent, StringComparison.OrdinalIgnoreCase);

        // Explicit service + layer write grant succeeds.
        builder.Find("[data-scope-service]").Change("parcels");
        builder.Find("[data-scope-layer]").Change("tax_lots");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("write:parcels/tax_lots", perms);

        // Execute grant without process ID is rejected; with explicit process ID succeeds.
        builder.Find("[data-scope-action]").Change("execute");
        builder.Find("[data-scope-add]").Click();
        Assert.NotEmpty(builder.FindAll("[data-scope-error]"));

        builder.Find("[data-scope-process]").Input("buffer-analysis");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("execute:parcels/buffer-analysis", perms);
    }

    // ── OperateApiKeysPage (Kind, Expiry, Restrictions, Rotate) ──────────────

    [Fact]
    public void ApiKeysPage_CreatesAgentKeyWithRestrictions_RotatesAndUpdatesRestrictions()
    {
        var keyId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var handler = new SecurityApiHandler(keyId);
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(new FixedAuthority());

        var page = ctx.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-apikey-preset='ai-agent']")));

        // Fill Create form: Name + AI Agent preset + 30d expiry + Referrer & IP restrictions.
        page.Find("#api-key-name").Change("Field Copilot");
        page.Find("[data-apikey-preset='ai-agent']").Click();
        page.Find("[data-apikey-expiry-preset]").Change("30d");
        page.Find("[data-apikey-referrer-input]").Input("https://maps.example.com");
        page.Find("[data-apikey-referrer-add]").Click();
        page.Find("[data-apikey-ip-input]").Input("203.0.113.0/24");
        page.Find("[data-apikey-ip-add]").Click();
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal("hn_live_created_secret", page.Find("#api-key-secret").GetAttribute("value")));
        using (var createBody = JsonDocument.Parse(handler.LastRequestBody!))
        {
            Assert.Equal("Field Copilot", createBody.RootElement.GetProperty("name").GetString());
            Assert.Equal("agent", createBody.RootElement.GetProperty("kind").GetString());
            Assert.Equal("https://maps.example.com", createBody.RootElement.GetProperty("allowedReferrers")[0].GetString());
            Assert.Equal("203.0.113.0/24", createBody.RootElement.GetProperty("allowedIpRanges")[0].GetString());
            Assert.True(createBody.RootElement.TryGetProperty("expiresAt", out var exp) && exp.ValueKind == JsonValueKind.String);
        }

        // Dismiss secret so table actions become enabled.
        page.FindAll("button").Single(b => b.TextContent == "I saved the key").Click();
        Assert.Contains("Agent", page.Find("[data-apikey-row-kind]").TextContent, StringComparison.Ordinal);

        // Rotate key (with confirm) -> reveals rotated one-time secret.
        page.Find($"[data-apikey-rotate='{keyId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Equal("hn_live_rotated_secret", page.Find("#api-key-secret").GetAttribute("value")));
        Assert.EndsWith($"/{keyId:D}/rotate", handler.LastRequestPath);

        page.FindAll("button").Single(b => b.TextContent == "I saved the key").Click();

        // Update restrictions via modal -> sends PATCH /{id}/restrictions.
        page.Find($"[data-apikey-restrictions='{keyId}']").Click();
        page.Find("[data-edit-ip-input]").Input("198.51.100.0/24");
        page.Find("[data-edit-ip-add]").Click();
        page.Find("[data-edit-restrictions-save]").Click();

        page.WaitForAssertion(() => Assert.EndsWith($"/{keyId:D}/restrictions", handler.LastRequestPath));
        Assert.Equal(HttpMethod.Patch, handler.LastRequestMethod);
        Assert.Empty(page.FindAll("[data-apikey-restrictions-modal]"));
    }

    // ── OperateIdentityProvidersPage (OIDC CRUD + Test + Revisions/Undo) ────

    [Fact]
    public void IdentityProvidersPage_CreatesTestsLoadsRevisionsUndoesAndDeletesProvider()
    {
        var providerId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var handler = new SecurityApiHandler(providerId);
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);

        var page = ctx.Render<OperateIdentityProvidersPage>();
        page.WaitForAssertion(() => Assert.Contains("No identity providers", page.Markup, StringComparison.Ordinal));

        // Add OIDC provider.
        page.Find("[data-oidc-add]").Click();
        page.Find("[data-oidc-name]").Change("Corporate Entra");
        page.Find("[data-oidc-type]").Change("entra-id");
        page.Find("[data-oidc-authority]").Change("https://login.microsoftonline.com/tenant/v2.0");
        page.Find("[data-oidc-client-id]").Change("entra-client-123");
        page.Find("[data-oidc-form]").Submit();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-oidc-row]")));
        Assert.Contains("Corporate Entra", page.Markup, StringComparison.Ordinal);

        // Test connection.
        page.Find($"[data-oidc-test='{providerId}']").Click();
        page.WaitForAssertion(() => Assert.Contains("Discovery document reachable", page.Find("[data-oidc-test-result]").TextContent, StringComparison.Ordinal));

        // Load revisions + undo latest change.
        page.Find($"[data-oidc-revisions='{providerId}']").Click();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[data-oidc-revision-row]").Count));
        page.Find("[data-oidc-undo]").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Contains("Undid latest change", page.Find("[data-oidc-status]").TextContent, StringComparison.Ordinal));

        // Delete provider with confirmation.
        page.Find($"[data-oidc-delete='{providerId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-oidc-row]")));
    }

    // ── OperateOAuthClientsPage (12 MCP Scopes + Custom + Secret) ───────────

    [Fact]
    public void OAuthClientsPage_RendersAll12McpScopesRegistersClientAndRevealsSecret()
    {
        var clientId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        var handler = new SecurityApiHandler(clientId);
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);

        var page = ctx.Render<OperateOAuthClientsPage>();
        page.WaitForAssertion(() => Assert.Equal(12, page.FindAll("[data-oauth-scope]").Count));

        page.Find("[data-oauth-name]").Change("MCP Automation");
        page.Find("[data-oauth-scope='honua.mcp.publish']").Change(true);
        page.Find("[data-oauth-custom-scope-input]").Input("custom.gis.sync");
        page.Find("[data-oauth-custom-scope-add]").Click();
        page.Find("[data-oauth-form]").Submit();

        page.WaitForAssertion(() => Assert.Equal("oauth-secret-once", page.Find("[data-oauth-secret-value]").GetAttribute("value")));
        using (var body = JsonDocument.Parse(handler.LastRequestBody!))
        {
            var scopes = body.RootElement.GetProperty("allowedScopes").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("honua.mcp.discover", scopes);
            Assert.Contains("honua.mcp.read", scopes);
            Assert.Contains("honua.mcp.publish", scopes);
            Assert.Contains("custom.gis.sync", scopes);
        }

        // Delete registered client.
        page.Find($"[data-oauth-delete='{clientId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-oauth-row]")));
    }

    // ── OperateDataSecurityPage (RLS & Field Masking Tabs) ──────────────────

    [Fact]
    public void DataSecurityPage_ManagesRlsAndFieldMaskPoliciesWithCatalogDropdowns()
    {
        var policyId = Guid.Parse("33333333-4444-5555-6666-777777777777");
        var handler = new SecurityApiHandler(policyId);
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);

        var page = ctx.Render<OperateDataSecurityPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-rls-form]")));

        // Roles loaded into dropdown from /api/v1/admin/roles.
        Assert.Contains("inspector", page.Find("[data-rls-role]").InnerHtml, StringComparison.Ordinal);

        // Create RLS policy.
        page.Find("[data-rls-role]").Change("inspector");
        page.Find("[data-rls-attribute]").Change("district_id");
        page.Find("[data-rls-claim]").Change("region");
        page.Find("[data-rls-comparison]").Change("equals");
        page.Find("[data-rls-form]").Submit();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-rls-row]")));
        Assert.Contains("district_id", page.Find("[data-rls-table]").TextContent, StringComparison.Ordinal);

        // Switch to Field Masking tab and create a mask policy.
        page.Find("[data-datasec-tab='masks']").Click();
        page.Find("[data-mask-role]").Change("viewer");
        page.Find("[data-mask-attribute]").Change("owner_ssn");
        page.Find("[data-mask-form]").Submit();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-mask-row]")));
        Assert.Contains("owner_ssn", page.Find("[data-mask-table]").TextContent, StringComparison.Ordinal);

        // Delete mask policy.
        page.Find($"[data-mask-delete='{policyId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-mask-row]")));
    }

    // ── Test Doubles ─────────────────────────────────────────────────────────

    private sealed class FixedAuthority : IConsoleAuthorityBindingValidator
    {
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("op-1");
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(binding == "op-1");
    }

    private sealed class SecurityApiHandler(Guid fixedId) : HttpMessageHandler
    {
        private bool _oidcCreated;
        public HttpMethod? LastRequestMethod { get; private set; }
        public string? LastRequestPath { get; private set; }
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestMethod = request.Method;
            LastRequestPath = request.RequestUri!.AbsolutePath;
            LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = LastRequestPath;

            // API Keys
            if (path.StartsWith("/api/v1/admin/api-keys", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get)
                    return Json(new { success = true, data = Array.Empty<AdminApiKeyResponse>() });
                if (path.EndsWith("/rotate", StringComparison.Ordinal))
                    return Json(new
                    {
                        success = true,
                        data = new AdminApiKeySecretResponse
                        {
                            ApiKey = MakeApiKey("Field Copilot", "agent", ["ops:read", "ops:propose"], ["https://maps.example.com"], ["203.0.113.0/24"]),
                            Key = "hn_live_rotated_secret",
                        }
                    });
                if (path.EndsWith("/restrictions", StringComparison.Ordinal))
                    return Json(new
                    {
                        success = true,
                        data = MakeApiKey("Field Copilot", "agent", ["ops:read", "ops:propose"], ["https://maps.example.com"], ["203.0.113.0/24", "198.51.100.0/24"])
                    });
                return Json(new
                {
                    success = true,
                    data = new AdminApiKeySecretResponse
                    {
                        ApiKey = MakeApiKey("Field Copilot", "agent", ["ops:read", "ops:propose"], ["https://maps.example.com"], ["203.0.113.0/24"]),
                        Key = "hn_live_created_secret",
                    }
                });
            }

            // OIDC Providers
            if (path.StartsWith("/api/v1/admin/oidc/providers", StringComparison.Ordinal))
            {
                if (path.EndsWith("/test", StringComparison.Ordinal))
                    return Json(new
                    {
                        success = true,
                        data = new AdminOidcProviderTestResponse
                        {
                            ProviderId = fixedId,
                            IsReachable = true,
                            Message = "Discovery document reachable.",
                            TestedAt = DateTimeOffset.UtcNow,
                        }
                    });
                if (path.EndsWith("/revisions", StringComparison.Ordinal))
                    return Json(new
                    {
                        success = true,
                        data = new[]
                        {
                            new AdminSettingsRevisionResponse { RevisionId = 2, Change = "updated", Generation = 2, ChangedAt = DateTimeOffset.UtcNow },
                            new AdminSettingsRevisionResponse { RevisionId = 1, Change = "created", Generation = 1, ChangedAt = DateTimeOffset.UtcNow.AddMinutes(-5) },
                        }
                    });
                if (path.EndsWith("/undo", StringComparison.Ordinal))
                    return Json(new
                    {
                        success = true,
                        data = new AdminSettingsRevisionResponse { RevisionId = 3, Change = "updated", Generation = 3, RestoredFrom = 1, ChangedAt = DateTimeOffset.UtcNow }
                    });
                if (request.Method == HttpMethod.Delete)
                {
                    _oidcCreated = false;
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (request.Method == HttpMethod.Get)
                    return Json(new
                    {
                        success = true,
                        data = _oidcCreated
                            ? new[]
                            {
                                new AdminOidcProviderResponse
                                {
                                    ProviderId = fixedId,
                                    Name = "Corporate Entra",
                                    ProviderType = "entra-id",
                                    Authority = "https://login.microsoftonline.com/tenant/v2.0",
                                    ClientId = "entra-client-123",
                                    Enabled = true,
                                    IsHealthy = true,
                                    CreatedAt = DateTimeOffset.UtcNow,
                                    UpdatedAt = DateTimeOffset.UtcNow,
                                }
                            }
                            : Array.Empty<AdminOidcProviderResponse>()
                    });
                _oidcCreated = true;
                return Json(new
                {
                    success = true,
                    data = new AdminOidcProviderResponse
                    {
                        ProviderId = fixedId,
                        Name = "Corporate Entra",
                        ProviderType = "entra-id",
                        Authority = "https://login.microsoftonline.com/tenant/v2.0",
                        ClientId = "entra-client-123",
                        Enabled = true,
                        IsHealthy = true,
                        CreatedAt = DateTimeOffset.UtcNow,
                        UpdatedAt = DateTimeOffset.UtcNow,
                    }
                });
            }

            // OAuth2 Clients
            if (path.StartsWith("/api/v1/admin/oauth-clients", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Delete)
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                if (request.Method == HttpMethod.Get)
                    return Json(new { success = true, data = Array.Empty<AdminOAuthClientResponse>() });
                return Json(new
                {
                    success = true,
                    data = new AdminOAuthClientSecretResponse
                    {
                        Client = new AdminOAuthClientResponse
                        {
                            Id = fixedId,
                            ClientId = "honua_cli_abc",
                            ClientType = "confidential",
                            Name = "MCP Automation",
                            AllowedGrantTypes = ["client_credentials"],
                            AllowedScopes = ["honua.mcp.discover", "honua.mcp.read", "honua.mcp.publish", "custom.gis.sync"],
                            Status = "active",
                        },
                        ClientSecret = "oauth-secret-once",
                    }
                });
            }

            // Roles
            if (path.StartsWith("/api/v1/admin/roles", StringComparison.Ordinal))
            {
                return Json(new
                {
                    success = true,
                    data = new[]
                    {
                        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "admin" },
                        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "viewer" },
                        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "inspector" },
                    }
                });
            }

            // RLS Policies
            if (path.StartsWith("/api/v1/admin/rls-policies", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Delete) return new HttpResponseMessage(HttpStatusCode.NoContent);
                if (request.Method == HttpMethod.Get) return Json(new { success = true, data = Array.Empty<AdminRlsPolicyResponse>() });
                return Json(new
                {
                    success = true,
                    data = new AdminRlsPolicyResponse
                    {
                        PolicyId = fixedId,
                        Role = "inspector",
                        Service = "*",
                        Layer = "*",
                        Attribute = "district_id",
                        ClaimType = "region",
                        Comparison = "equals",
                    }
                });
            }

            // Field Mask Policies
            if (path.StartsWith("/api/v1/admin/field-mask-policies", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Delete) return new HttpResponseMessage(HttpStatusCode.NoContent);
                if (request.Method == HttpMethod.Get) return Json(new { success = true, data = Array.Empty<AdminFieldMaskPolicyResponse>() });
                return Json(new
                {
                    success = true,
                    data = new AdminFieldMaskPolicyResponse
                    {
                        PolicyId = fixedId,
                        Role = "viewer",
                        Service = "*",
                        Layer = "*",
                        Attribute = "owner_ssn",
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private AdminApiKeyResponse MakeApiKey(
            string name,
            string kind,
            IReadOnlyList<string> perms,
            IReadOnlyList<string>? referrers,
            IReadOnlyList<string>? ips) => new()
        {
            Id = fixedId,
            Name = name,
            KeyPrefix = "hn_live",
            Kind = kind,
            Permissions = perms,
            Status = "active",
            AllowedReferrers = referrers,
            AllowedIpRanges = ips,
        };

        private static HttpResponseMessage Json<T>(T payload) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, WebJson), Encoding.UTF8, "application/json")
        };
    }
}
