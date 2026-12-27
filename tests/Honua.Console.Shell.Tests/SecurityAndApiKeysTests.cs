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
    [Fact]
    public void ApiKeyPermissionBuilder_AgentPresetAndAdminCheckboxGrantPermissions()
    {
        using var ctx = new BunitContext();
        var state = new PermissionBuilderState();
        var builder = RenderPermissionBuilder(ctx, state);

        builder.Find("[data-apikey-preset='ai-agent']").Click();
        Assert.Equal("agent", state.Kind);
        Assert.Equal(["read:*", "admin:write"], state.Permissions);
        var presetHelp = builder.Find("[data-apikey-agent-preset-help]").TextContent;
        Assert.Contains("read every Layer", presetHelp, StringComparison.Ordinal);
        Assert.Contains("edit its own Studio drafts", presetHelp, StringComparison.Ordinal);
        Assert.Contains("waits for one person's approval", presetHelp, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot change anything", presetHelp, StringComparison.Ordinal);

        builder.Render(p => BindPermissionBuilder(p, state));
        builder.Find("[data-apikey-grant='admin:approve']").Change(true);
        Assert.Contains("admin:approve", state.Permissions);
    }

    [Fact]
    public void ApiKeyPermissionBuilder_ScopeBuilderRefusesWriteWildcardsAndExecuteWithoutProcess()
    {
        using var ctx = new BunitContext();
        var state = new PermissionBuilderState();
        var builder = RenderPermissionBuilder(ctx, state);

        builder.Find("[data-scope-action]").Change("write");
        builder.Find("[data-scope-service]").Change("__custom__");
        builder.Find("[data-scope-service-custom]").Input("parcels*");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("Wildcards", builder.Find("[data-scope-error]").TextContent, StringComparison.OrdinalIgnoreCase);

        builder.Find("[data-scope-service]").Change("parcels");
        builder.Find("[data-scope-layer]").Change("tax_lots");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("write:parcels/tax_lots", state.Permissions);

        builder.Find("[data-scope-action]").Change("execute");
        builder.Find("[data-scope-add]").Click();
        Assert.NotEmpty(builder.FindAll("[data-scope-error]"));

        builder.Find("[data-scope-process]").Input("buffer-analysis");
        builder.Find("[data-scope-add]").Click();
        Assert.Contains("execute:parcels/buffer-analysis", state.Permissions);
    }

    [Fact]
    public void ApiKeysPage_CreatesAgentKeyWithRestrictions_RotatesAndUpdatesRestrictions()
    {
        var keyId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var handler = new SecurityApiHandler(keyId);
        using var ctx = new BunitContext();
        using var client = RegisterApiKeysServices(ctx, handler);

        var page = ctx.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-apikey-preset='ai-agent']")));
        CreateRestrictedAgentKey(page);

        page.WaitForAssertion(() => Assert.Equal("hn_live_created_secret", page.Find("#api-key-secret").GetAttribute("value")));
        AssertRestrictedAgentKeyRequest(handler.LastRequestBody!);
        page.FindAll("button").Single(b => b.TextContent == "I saved the key").Click();
        Assert.Contains("Agent", page.Find("[data-apikey-row-kind]").TextContent, StringComparison.Ordinal);

        page.Find($"[data-apikey-rotate='{keyId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Equal("hn_live_rotated_secret", page.Find("#api-key-secret").GetAttribute("value")));
        Assert.EndsWith($"/{keyId:D}/rotate", handler.LastRequestPath);
        page.FindAll("button").Single(b => b.TextContent == "I saved the key").Click();

        page.Find($"[data-apikey-restrictions='{keyId}']").Click();
        page.Find("[data-edit-ip-input]").Input("198.51.100.0/24");
        page.Find("[data-edit-ip-add]").Click();
        page.Find("[data-edit-restrictions-save]").Click();

        page.WaitForAssertion(() => Assert.EndsWith($"/{keyId:D}/restrictions", handler.LastRequestPath));
        Assert.Equal(HttpMethod.Patch, handler.LastRequestMethod);
        Assert.Empty(page.FindAll("[data-apikey-restrictions-modal]"));
    }

    private static IRenderedComponent<ApiKeyPermissionBuilder> RenderPermissionBuilder(BunitContext ctx, PermissionBuilderState state) =>
        ctx.Render<ApiKeyPermissionBuilder>(p => BindPermissionBuilder(p, state));

    private static void BindPermissionBuilder(ComponentParameterCollectionBuilder<ApiKeyPermissionBuilder> parameters, PermissionBuilderState state) =>
        parameters
            .Add(c => c.Permissions, state.Permissions)
            .Add(c => c.PermissionsChanged, next => { state.Permissions = next; })
            .Add(c => c.KeyKind, state.Kind)
            .Add(c => c.KeyKindChanged, next => { state.Kind = next; })
            .Add(c => c.Services, PermissionBuilderState.Catalog);

    private static HonuaAdminOperateHttpClient RegisterApiKeysServices(BunitContext ctx, SecurityApiHandler handler)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(new FixedAuthority());
        return client;
    }

    private static void CreateRestrictedAgentKey(IRenderedComponent<OperateApiKeysPage> page)
    {
        page.Find("#api-key-name").Change("Field Copilot");
        page.Find("[data-apikey-preset='ai-agent']").Click();
        page.Find("[data-apikey-expiry-preset]").Change("30d");
        page.Find("[data-apikey-referrer-input]").Input("https://maps.example.com");
        page.Find("[data-apikey-referrer-add]").Click();
        page.Find("[data-apikey-ip-input]").Input("203.0.113.0/24");
        page.Find("[data-apikey-ip-add]").Click();
        page.Find("form").Submit();
    }

    private static void AssertRestrictedAgentKeyRequest(string requestBody)
    {
        using var createBody = JsonDocument.Parse(requestBody);
        var root = createBody.RootElement;
        Assert.Equal("Field Copilot", root.GetProperty("name").GetString());
        Assert.Equal("agent", root.GetProperty("kind").GetString());
        Assert.Equal("https://maps.example.com", root.GetProperty("allowedReferrers")[0].GetString());
        Assert.Equal("203.0.113.0/24", root.GetProperty("allowedIpRanges")[0].GetString());
        Assert.True(root.TryGetProperty("expiresAt", out var expiry) && expiry.ValueKind == JsonValueKind.String);
    }

    private sealed class PermissionBuilderState
    {
        public static readonly IReadOnlyList<OperateServiceDetail> Catalog =
        [
            new OperateServiceDetail("parcels", "Parcels", "FeatureServer", "Running", "honua-server",
                [new OperateServiceLayer(5, "tax_lots", "Polygon", "conn-1-layer-5", "public.tax_lots")], [], [])
        ];

        public IReadOnlyList<string> Permissions { get; set; } = [];

        public string Kind { get; set; } = "standard";
    }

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
        page.WaitForAssertion(() => Assert.Contains("No OpenID Connect providers", page.Markup, StringComparison.Ordinal));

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

    [Fact]
    public void OAuthClientsPage_OffersServerDefinedScopesRegistersClientAndRevealsSecret()
    {
        var clientId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        var handler = new SecurityApiHandler(clientId);
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);

        var page = ctx.Render<OperateOAuthClientsPage>();
        page.WaitForAssertion(() => Assert.Equal(
            ["parcels:read", "parcels:write"],
            page.FindAll("[data-oauth-scope]").Select(option => option.GetAttribute("data-oauth-scope"))));

        page.Find("[data-oauth-name]").Change("Parcel sync");
        page.Find("[data-oauth-scope='parcels:read']").Change(true);
        page.Find("[data-oauth-form]").Submit();

        page.WaitForAssertion(() => Assert.Equal("oauth-secret-once", page.Find("[data-oauth-secret-value]").GetAttribute("value")));
        using (var body = JsonDocument.Parse(handler.LastRequestBody!))
        {
            var scopes = body.RootElement.GetProperty("allowedScopes").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(["parcels:read"], scopes);
        }

        // Delete registered client.
        var oauthDelete = page.Find($"[data-oauth-delete='{clientId}']");
        Assert.Contains("Parcel sync", oauthDelete.GetAttribute("aria-label"), StringComparison.Ordinal);
        oauthDelete.Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-oauth-row]")));
    }

    [Fact]
    public void OAuthClientsPage_WithoutDefinedScopes_BlocksOnlyClientCredentialsAndFlagsIneffectiveClients()
    {
        var handler = new SecurityApiHandler(Guid.NewGuid())
        {
            DefinedScopes = [],
            RegisteredClients =
            [
                new()
                {
                    Id = Guid.NewGuid(),
                    ClientId = "honua_cli_old",
                    ClientType = "confidential",
                    Name = "Old client",
                    AllowedScopes = ["honua.mcp.read"],
                    Status = "active",
                },
            ],
        };
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);

        var page = ctx.Render<OperateOAuthClientsPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-oauth-scopes-empty]")));
        Assert.True(page.Find("[data-oauth-create]").HasAttribute("disabled"));
        Assert.Empty(page.FindAll("[data-oauth-scope]"));

        page.Find("[data-oauth-grant='client_credentials']").Change(false);
        page.Find("[data-oauth-grant='authorization_code']").Change(true);
        Assert.False(page.Find("[data-oauth-create]").HasAttribute("disabled"));
        Assert.Empty(page.FindAll("[data-oauth-scope-picker]"));
        Assert.Contains("grants nothing", page.Find("[data-oauth-scope-undefined='honua.mcp.read']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void OAuthClientsPage_ClientCredentialsAndSignInGrants_CannotBeCombined()
    {
        var handler = new SecurityApiHandler(Guid.NewGuid());
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.example/");
        using var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new(baseUri));
        ctx.Services.AddSingleton<IHonuaAdminOperateClient>(client);
        var page = ctx.Render<OperateOAuthClientsPage>();
        page.WaitForElement("[data-oauth-scope='parcels:read']").Change(true);

        page.Find("[data-oauth-grant='authorization_code']").Change(true);
        page.Find("[data-oauth-grant='refresh_token']").Change(true);
        Assert.Equal(["authorization_code", "refresh_token"], CheckedGrants());
        page.Find("[data-oauth-redirect-input]").Change("https://app.example.com/callback");
        page.Find("[data-oauth-redirect-add]").Click();

        page.Find("[data-oauth-grant='client_credentials']").Change(true);
        Assert.Equal(["client_credentials"], CheckedGrants());
        Assert.Contains("cannot do both", page.Find("[data-oauth-grant-help]").TextContent, StringComparison.Ordinal);
        page.Find("[data-oauth-name]").Change("Parcel sync");
        page.Find("[data-oauth-form]").Submit();

        page.WaitForElement("[data-oauth-secret-value]");
        using var body = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal(["client_credentials"], Values("allowedGrantTypes"));
        Assert.Empty(Values("redirectUris"));
        Assert.Equal(["parcels:read"], Values("allowedScopes"));

        IEnumerable<string?> CheckedGrants() => page.FindAll("[data-oauth-grant]")
            .Where(grant => grant.HasAttribute("checked"))
            .Select(grant => grant.GetAttribute("data-oauth-grant"));

        string?[] Values(string property) =>
            [.. body.RootElement.GetProperty(property).EnumerateArray().Select(value => value.GetString())];
    }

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
        CreateRlsPolicyAndVerify(page);

        // Switch to Field Masking tab and create a mask policy.
        page.Find("[data-datasec-tab='masks']").Click();
        page.Find("[data-mask-role]").Change("viewer");
        page.Find("[data-mask-attribute]").Change("owner_ssn");
        SubmitAndConfirm(page, "[data-mask-form]");

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-mask-row]")));
        Assert.Contains("owner_ssn", page.Find("[data-mask-table]").TextContent, StringComparison.Ordinal);

        // Delete mask policy.
        DeleteMaskPolicyAndVerify(page, policyId);
    }

    private static void CreateRlsPolicyAndVerify(IRenderedComponent<OperateDataSecurityPage> page)
    {
        page.Find("[data-rls-role]").Change("inspector");
        page.Find("[data-rls-attribute]").Change("district_id");
        page.Find("[data-rls-claim]").Change("region");
        page.Find("[data-rls-comparison]").Change("equals");
        SubmitAndConfirm(page, "[data-rls-form]");
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-rls-row]")));
        Assert.Contains("district_id", page.Find("[data-rls-table]").TextContent, StringComparison.Ordinal);
    }

    private static void DeleteMaskPolicyAndVerify(IRenderedComponent<OperateDataSecurityPage> page, Guid policyId)
    {
        var maskDelete = page.Find($"[data-mask-delete='{policyId}']");
        Assert.Contains("owner_ssn", maskDelete.GetAttribute("aria-label"), StringComparison.Ordinal);
        maskDelete.Click();
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-mask-row]")));
    }

    private static void SubmitAndConfirm(IRenderedComponent<OperateDataSecurityPage> page, string form)
    {
        page.Find(form).Submit();
        page.Find("[data-console-confirm-accept]").Click();
    }

    private sealed class FixedAuthority : IConsoleAuthorityBindingValidator
    {
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("op-1");
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(binding == "op-1");
    }
}
