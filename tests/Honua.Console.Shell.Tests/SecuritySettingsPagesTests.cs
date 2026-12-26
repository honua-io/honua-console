using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed partial class SecuritySettingsPagesTests
{
    private static readonly Guid ProviderId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static readonly AdminOidcProviderResponse Entra = new()
    {
        ProviderId = ProviderId,
        Name = "Corporate Entra",
        ProviderType = "entra-id",
        Authority = "https://login.example.com/v2.0",
        ClientId = "client-1",
        Enabled = true,
        IsHealthy = true,
    };

    [Theory]
    [InlineData("standard", " Reads and edits the data of every service.")]
    [InlineData("agent", "")]
    public void AdminWriteGrantStatesWhatAKeyOfThatKindCanDo(string kind, string addition)
    {
        using var context = new BunitContext();
        var builder = context.Render<ApiKeyPermissionBuilder>(parameters => parameters.Add(component => component.KeyKind, kind));

        Assert.Equal(
            $"Create, change, and delete layers, services, connections, server settings, and data security policies. Does not manage users, roles, sign-in providers, or API keys.{addition}",
            builder.Find("[data-apikey-grant-option='admin:write'] small").TextContent);
    }

    [Fact]
    public void EditingAProviderSendsOnlyTheChangedFields()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { StoredProviders = [Entra] });
        page.Click($"[data-oidc-edit='{ProviderId}']");
        page.View.Find("[data-oidc-name]").Change("Staff sign-in");
        page.View.Find("[data-oidc-form]").Submit();

        page.View.WaitForAssertion(() => Assert.Equal(1, page.Server.Writes));
        Assert.Equal(["name"], page.SentValues());
    }

    [Fact]
    public void SavingAnUnchangedProviderSendsNothing()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { StoredProviders = [Entra] });
        page.Click($"[data-oidc-edit='{ProviderId}']");
        page.View.Find("[data-oidc-form]").Submit();

        Assert.Equal(0, page.Server.Writes);
        Assert.Contains("nothing was saved", page.View.Find("[data-oidc-status]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void SavingAnUnchangedProviderClearsAnEarlierError()
    {
        const string refused = "Name, Authority URL, and Client ID are required.";
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { StoredProviders = [Entra] });
        page.Click($"[data-oidc-edit='{ProviderId}']");
        page.View.Find("[data-oidc-name]").Change(string.Empty);
        page.View.Find("[data-oidc-form]").Submit();
        Assert.Contains(refused, page.View.Markup, StringComparison.Ordinal);

        page.View.Find("[data-oidc-name]").Change(Entra.Name);
        page.View.Find("[data-oidc-form]").Submit();

        Assert.Contains("nothing was saved", page.View.Find("[data-oidc-status]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain(refused, page.View.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ProvidersFromTheServerConfigurationAreListedWithoutActions()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId)
        {
            StoredProviders = [Entra],
            ConfiguredProviders = new()
            {
                Enabled = true,
                Providers =
                [
                    new() { Type = "Okta", DisplayName = "County Okta", Enabled = true, IsConfigurationValid = true, CallbackPath = "/signin-oidc-okta" },
                    new() { Type = "Google", DisplayName = "Google", CallbackPath = "/signin-oidc-google" },
                    new() { Type = "entra-id", DisplayName = Entra.Name, Authority = Entra.Authority, Enabled = true, IsConfigurationValid = true },
                ],
            },
        });

        var row = Assert.Single(page.View.FindAll("[data-configured-idp-row]"));
        Assert.Contains("County Okta", row.TextContent, StringComparison.Ordinal);
        Assert.Empty(row.QuerySelectorAll("button"));
        Assert.Single(page.View.FindAll("[data-oidc-row]"));
    }

    [Fact]
    public void UnreadServerConfigurationIsNotReportedAsNoProviders()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { ConfiguredProviders = null });

        Assert.NotEmpty(page.View.FindAll("[data-configured-idp-issue]"));
        Assert.Contains("No OpenID Connect providers added in Console", page.View.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("providers configured", page.View.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("on", "enabled")]
    [InlineData("on", "disabled")]
    [InlineData("on", "none")]
    [InlineData("off", "enabled")]
    [InlineData("off", "none")]
    public void AnEmptyProviderListSpeaksOfOpenIdConnectOnly(string signIn, string provider)
    {
        AdminIdentityProviderStatus configured = new()
        {
            Type = "Okta",
            DisplayName = "County Okta",
            Enabled = provider == "enabled",
            IsConfigurationValid = true,
            CallbackPath = "/signin-oidc-okta",
        };
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId)
        {
            ConfiguredProviders = new() { Enabled = signIn == "on", Providers = provider == "none" ? [] : [configured] },
        });

        Assert.Equal(
            signIn == "off" ? ["Sign-in with OpenID Connect providers is turned off in the server configuration."] : [],
            page.View.FindAll("[data-configured-idp-off]").Select(notice => notice.TextContent));
        Assert.Equal(
            "This page lists OpenID Connect providers only. SAML sign-in is not shown on this page.",
            page.View.Find("[data-idp-scope]").TextContent);
        Assert.Contains(
            provider == "none" ? "No OpenID Connect providers configured" : "No OpenID Connect providers added in Console",
            page.View.Markup, StringComparison.Ordinal);
        Assert.Equal(provider == "none" ? 0 : 1, page.View.FindAll("[data-configured-idp-row]").Count);
        Assert.Contains("also depends on the server configuration", page.View.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Sign-in uses", page.View.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("to enable", page.View.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ATestStaysInLastCheckUntilThePageIsLeft()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { StoredProviders = [Entra] });
        Assert.Equal("Not recorded", page.View.Find("[data-oidc-last-check]").TextContent);
        Assert.DoesNotContain("Healthy", page.View.Find("[data-oidc-row]").TextContent, StringComparison.Ordinal);

        page.Click($"[data-oidc-test='{ProviderId}']");
        page.View.WaitForAssertion(() => Assert.Contains("Healthy", page.View.Find("[data-oidc-row]").TextContent, StringComparison.Ordinal));
        page.Click("[data-oidc-refresh]");

        page.View.WaitForAssertion(() => Assert.NotEmpty(page.View.FindAll("[data-oidc-row]")));
        Assert.Contains("Healthy", page.View.Find("[data-oidc-row]").TextContent, StringComparison.Ordinal);
        Assert.NotEqual("Not recorded", page.View.Find("[data-oidc-last-check]").TextContent);

        using var opened = new SecurityPage<OperateIdentityProvidersPage>(page.Server);
        Assert.Equal("Not recorded", opened.View.Find("[data-oidc-last-check]").TextContent);
    }

    [Fact]
    public void IdentityProviderRowActionsCarryAccessibleProviderNames()
    {
        using var page = new SecurityPage<OperateIdentityProvidersPage>(new(ProviderId) { StoredProviders = [Entra] });

        Assert.Equal("Test identity provider Corporate Entra", page.View.Find($"[data-oidc-test='{ProviderId}']").GetAttribute("aria-label"));
        Assert.Equal("Edit identity provider Corporate Entra", page.View.Find($"[data-oidc-edit='{ProviderId}']").GetAttribute("aria-label"));
        Assert.Equal("View history for identity provider Corporate Entra", page.View.Find($"[data-oidc-revisions='{ProviderId}']").GetAttribute("aria-label"));
        Assert.Equal("Delete identity provider Corporate Entra", page.View.Find($"[data-oidc-delete='{ProviderId}']").GetAttribute("aria-label"));
    }

    [Fact]
    public void RedirectUriStillInTheTextFieldIsRegistered()
    {
        using var page = SignInClientForm();
        page.View.Find("[data-oauth-redirect-input]").Input("https://app.example.com/callback");

        page.View.Find("[data-oauth-form]").Submit();

        page.View.WaitForAssertion(() => Assert.Equal(1, page.Server.Writes));
        using var body = JsonDocument.Parse(page.Server.LastRequestBody!);
        Assert.Equal("https://app.example.com/callback", Assert.Single(body.RootElement.GetProperty("redirectUris").EnumerateArray()).GetString());
    }

    [Fact]
    public void SignInClientWithoutARedirectUriIsNotRegistered()
    {
        using var page = SignInClientForm();

        page.View.Find("[data-oauth-form]").Submit();

        Assert.Equal(0, page.Server.Writes);
        Assert.Contains("Add at least one redirect URI", page.View.Markup, StringComparison.Ordinal);
    }

    private static SecurityPage<OperateOAuthClientsPage> SignInClientForm()
    {
        var page = new SecurityPage<OperateOAuthClientsPage>(new(Guid.NewGuid()));
        page.View.Find("[data-oauth-name]").Change("Field app");
        page.View.Find("[data-oauth-grant='authorization_code']").Change(true);
        return page;
    }

    private sealed class SecurityPage<TPage> : IDisposable where TPage : IComponent
    {
        private readonly BunitContext _context = new();
        private readonly HonuaAdminOperateHttpClient _client;

        public SecurityPage(SecurityApiHandler server)
        {
            Server = server;
            _context.JSInterop.Mode = JSRuntimeMode.Loose;
            var baseUri = new Uri("https://honua.example/");
            _client = new(new HttpClient(server) { BaseAddress = baseUri }, new(baseUri));
            _context.Services.AddSingleton<IHonuaAdminOperateClient>(_client);
            View = _context.Render<TPage>();
            View.WaitForState(() => !View.Markup.Contains("Loading ", StringComparison.Ordinal));
        }

        public SecurityApiHandler Server { get; }

        public IRenderedComponent<TPage> View { get; }

        public void Click(string selector) => View.Find(selector).Click();

        public string[] SentValues()
        {
            using var body = JsonDocument.Parse(Server.LastRequestBody!);
            return [.. body.RootElement.EnumerateObject().Where(value => value.Value.ValueKind != JsonValueKind.Null).Select(value => value.Name)];
        }

        public void Dispose()
        {
            _context.Dispose();
            _client.Dispose();
        }
    }
}
