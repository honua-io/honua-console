using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class BrowserSignInPageTests
{
    [Fact]
    public async Task ExpiredBrowserSessionLinksToMountedSignInAndPreservesDestination()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication());
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/console/operate/connections");
        var notice = context.Render<ConsoleConnectionNotice>(parameters => parameters.Add(value => value.States,
            new[] { new OperateCapabilityState("Resources", "Unauthorized", "contract", "Expired") { StatusCode = 401 } }));
        Assert.Equal("/console/auth/signin?returnTo=%2Foperate%2Fconnections", notice.Find("a").GetAttribute("href"));
        context.Render<RedirectToLogin>();
        Assert.Equal("http://localhost/console/auth/signin?returnTo=%2Foperate%2Fconnections", navigation.Uri);
    }

    [Fact]
    public async Task PasswordSubmissionDisablesDuplicatesAndKeepsTheApplicationBase()
    {
        await using var context = CreateContext();
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        page.WaitForAssertion(() => Assert.True(page.Find("button").HasAttribute("disabled")));
        Assert.Equal("operator-password", authentication.Password);
        Assert.Empty(page.FindAll("a[href$='/environments/new']"));
        Assert.Contains("/operate/connections", page.Find("dl").TextContent, StringComparison.Ordinal);
        authentication.Completion.SetResult();
        await submission;
        Assert.Equal("http://localhost/console/operate/connections", context.Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task PasswordSignInRemainsAvailableAlongsideIdentityProviders()
    {
        await using var context = CreateContext();
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        context.Services.AddSingleton<IConsoleOidcAuthentication>(new StubOidc());
        var page = context.Render<AuthSignInPage>();
        Assert.Single(page.FindAll("button[type=button]"));
        Assert.Single(page.FindAll("button[type=submit]"));
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        Assert.Equal("operator-password", authentication.Password);
        authentication.Completion.SetResult();
        await submission;
        Assert.Equal("http://localhost/console/operate/connections", context.Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task PasswordSignInAsksOnlyForTheAdminPassword()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication());
        var page = context.Render<AuthSignInPage>();

        Assert.Empty(page.FindAll("input[name=username],[data-signin-username]"));
        var password = Assert.Single(page.FindAll("form input"));
        Assert.Equal("password", password.GetAttribute("type"));
        Assert.Equal("current-password", password.GetAttribute("autocomplete"));
        Assert.Contains("admin password", page.Find("[data-signin-breakglass]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("username", page.Find("form").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("initial setup", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("built-in", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DeniedPasswordClearsTheFieldAndAllowsRetryWithoutExposingServerDetails()
    {
        await using var context = CreateContext();
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        authentication.Completion.SetException(new HttpRequestException("private server details", null, System.Net.HttpStatusCode.Unauthorized));
        await submission;
        Assert.Contains("The password was not accepted", page.Find("[role=alert]").TextContent);
        Assert.DoesNotContain("private server details", page.Markup);
        Assert.Equal(string.Empty, page.Find("input[type=password]").GetAttribute("value") ?? string.Empty);
        Assert.False(page.Find("button").HasAttribute("disabled"));
        Assert.EndsWith("/auth/signin?returnTo=%2Foperate%2Fconnections", context.Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task RateLimitedSignInShowsWaitHintInsteadOfConnectionError()
    {
        await using var context = CreateContext();
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        var rateLimited = new HttpRequestException("429", null, System.Net.HttpStatusCode.TooManyRequests);
        rateLimited.Data[Honua.Console.Contracts.ConsoleFailureReceiptParser.RetryAfterSecondsDataKey] = 45d;
        authentication.Completion.SetException(rateLimited);
        await submission;
        var alert = page.Find("[role=alert]").TextContent;
        Assert.Contains("Too many sign-in attempts", alert);
        Assert.Contains("Wait 45 seconds and try again.", alert);
        Assert.DoesNotContain("Check the server connection", alert);
    }

    [Fact]
    public async Task ServiceUnavailableSignInShowsTemporaryUnavailableNotice()
    {
        await using var context = CreateContext();
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        var unavailable = new HttpRequestException("503", null, System.Net.HttpStatusCode.ServiceUnavailable);
        unavailable.Data[Honua.Console.Contracts.ConsoleFailureReceiptParser.RetryableDataKey] = true;
        authentication.Completion.SetException(unavailable);
        await submission;
        var alert = page.Find("[role=alert]").TextContent;
        Assert.Contains("Service temporarily unavailable", alert);
        Assert.DoesNotContain("Check the server connection", alert);
    }

    [Fact]
    public async Task BadRequestCsrfOverPlainHttpExplainsHttpsRequirement()
    {
        await using var context = CreateContext(new MountedNavigation(
            "http://console.example.test/console/",
            "http://console.example.test/console/auth/signin?returnTo=%2Foperate%2Fconnections"));
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        var refused = new HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest);
        refused.Data[Honua.Console.Shell.Security.ConsoleAuthConstants.HttpsRequiredDataKey] = true;
        authentication.Completion.SetException(refused);
        await submission;
        var alert = page.Find("[role=alert]").TextContent;
        Assert.Contains("HTTPS", alert);
        Assert.Contains("plain HTTP", alert);
        Assert.DoesNotContain("password was not accepted", alert);
    }

    [Fact]
    public async Task BadRequestCsrfBehindProxyExplainsForwardedProtoHeaders()
    {
        await using var context = CreateContext(new MountedNavigation(
            "https://console.example.test/console/",
            "https://console.example.test/console/auth/signin?returnTo=%2Foperate%2Fconnections"));
        var authentication = new PendingAuthentication();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(authentication);
        var page = context.Render<AuthSignInPage>();
        page.Find("input[type=password]").Change("operator-password");
        var submission = page.Find("form").SubmitAsync();
        var refused = new HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest);
        refused.Data[Honua.Console.Shell.Security.ConsoleAuthConstants.HttpsRequiredDataKey] = true;
        authentication.Completion.SetException(refused);
        await submission;
        var alert = page.Find("[role=alert]").TextContent;
        Assert.Contains("X-Forwarded-Proto", alert);
        Assert.DoesNotContain("password was not accepted", alert);
    }

    [Fact]
    public async Task UnsupportedIdentityProviderDoesNotSendPasswordOrUseTheLegacyHostBridge()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication { SupportsPasswordSignIn = false });
        var page = context.Render<AuthSignInPage>();
        Assert.Empty(page.FindAll("input, button"));
        Assert.Contains("not available", page.Find("[role=status]").TextContent);
    }

    [Theory]
    [InlineData("/operate/connections")]
    [InlineData("/operate/settings")]
    [InlineData("/publish")]
    public async Task ProviderSelectionUsesTheServerLabelAndPreservesReturnRoute(string returnTo)
    {
        await using var context = CreateContext();
        var oidc = new StubOidc();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication { SupportsPasswordSignIn = false });
        context.Services.AddSingleton<IConsoleOidcAuthentication>(oidc);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/console/auth/signin?returnTo=" + Uri.EscapeDataString(returnTo));
        var page = context.Render<AuthSignInPage>();
        Assert.Empty(page.FindAll("input"));
        await page.Find("button").ClickAsync(new());
        Assert.Equal("entra", oidc.Provider);
        Assert.Equal(returnTo, oidc.ReturnTo);
        Assert.Equal("https://identity.example/authorize", ((MountedNavigation)context.Services.GetRequiredService<NavigationManager>()).ExternalDestination);
    }

    [Fact]
    public async Task ProviderDiscoveryTimeoutShowsRecoveryMessage()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleOidcAuthentication>(new StubOidc { TimeoutAt = "discovery" });
        var page = context.Render<AuthSignInPage>();
        Assert.Contains("Identity providers could not be loaded", page.Markup);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("discovery")]
    public async Task PasswordServerWithoutProvidersKeepsPasswordSignInQuiet(string? timeoutAt)
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication());
        context.Services.AddSingleton<IConsoleOidcAuthentication>(new StubOidc { TimeoutAt = timeoutAt, NoProviders = true });
        var page = context.Render<AuthSignInPage>();
        Assert.Empty(page.FindAll("[role=alert], button[type=button], [data-signin-divider]"));
        Assert.Equal(timeoutAt is not null, page.Markup.Contains("Password sign-in is still available", StringComparison.Ordinal));
        Assert.Single(page.FindAll("input[type=password]"));
    }

    [Fact]
    public async Task ProviderButtonsPrecedeThePasswordField()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication());
        context.Services.AddSingleton<IConsoleOidcAuthentication>(new StubOidc());
        var page = context.Render<AuthSignInPage>();
        var controls = page.FindAll("form button[type=button], form input[type=password]");
        Assert.Equal(["BUTTON", "INPUT"], controls.Select(control => control.TagName).ToArray());
        Assert.Equal("Continue with Organization", controls[0].TextContent);
        Assert.Single(page.FindAll("[data-signin-divider]"));
    }

    [Fact]
    public async Task ProviderInitiationTimeoutAllowsRetry()
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleOidcAuthentication>(new StubOidc { TimeoutAt = "begin" });
        var page = context.Render<AuthSignInPage>();
        await page.Find("button").ClickAsync(new());
        Assert.Contains("Sign-in could not start", page.Markup);
        Assert.False(page.Find("button").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("https://evil.example/console/")]
    [InlineData("//evil.example/console/")]
    [InlineData("/../outside")]
    [InlineData("/%2e%2e/outside")]
    [InlineData("/operate/../../outside")]
    [InlineData("/operate\\outside")]
    [InlineData("/operate/settings\n")]
    public async Task InvalidReturnPathFallsBackBeforePasswordRenderingAndOidcSubmission(string returnTo)
    {
        await using var context = CreateContext();
        context.Services.AddSingleton<IConsoleBrowserAuthentication>(new PendingAuthentication());
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/console/auth/signin?returnTo=" + Uri.EscapeDataString(returnTo));
        var passwordPage = context.Render<AuthSignInPage>();
        Assert.Empty(passwordPage.FindAll("a[href$='/environments/new']"));
        Assert.Equal("/", passwordPage.FindAll("dl dd").Last().TextContent.Trim());
        passwordPage.Dispose();

        await using var oidcContext = CreateContext();
        var oidc = new StubOidc();
        oidcContext.Services.AddSingleton<IConsoleOidcAuthentication>(oidc);
        oidcContext.Services.GetRequiredService<NavigationManager>().NavigateTo("/console/auth/signin?returnTo=" + Uri.EscapeDataString(returnTo));
        var providerPage = oidcContext.Render<AuthSignInPage>();
        await providerPage.Find("button").ClickAsync(new());
        Assert.Equal("/", oidc.ReturnTo);
    }

    private sealed class StubOidc : IConsoleOidcAuthentication
    {
        public bool IsAvailable => true;
        public string? TimeoutAt { get; init; }
        public bool NoProviders { get; init; }
        public string? Provider { get; private set; }
        public string? ReturnTo { get; private set; }
        public Task<IReadOnlyList<ConsoleIdentityProvider>> GetProvidersAsync(CancellationToken cancellationToken = default) =>
            TimeoutAt == "discovery"
                ? Task.FromException<IReadOnlyList<ConsoleIdentityProvider>>(new TaskCanceledException())
                : Task.FromResult<IReadOnlyList<ConsoleIdentityProvider>>(NoProviders ? [] : [new("entra", "Organization")]);
        public Task<Uri> BeginAsync(string providerKey, string returnTo, CancellationToken cancellationToken = default)
        {
            if (TimeoutAt == "begin") return Task.FromException<Uri>(new TaskCanceledException());
            Provider = providerKey;
            ReturnTo = returnTo;
            return Task.FromResult(new Uri("https://identity.example/authorize"));
        }

    }

    private static BunitContext CreateContext(MountedNavigation? navigation = null)
    {
        var context = new BunitContext();
        context.Services.AddSingleton<IConsoleEnvironmentProfileStore>(new InMemoryConsoleEnvironmentProfileStore([
            new ConsoleEnvironmentProfile { Id = "configured-api", DisplayName = "Honua" }
        ]));
        context.Services.AddSingleton<IConsoleAccountSessionStore>(new InMemoryConsoleAccountSessionStore());
        context.Services.AddSingleton<NavigationManager>(navigation ?? new MountedNavigation());
        return context;
    }

    private sealed class MountedNavigation : NavigationManager
    {
        public MountedNavigation(
            string baseUri = "http://localhost/console/",
            string uri = "http://localhost/console/auth/signin?returnTo=%2Foperate%2Fconnections") =>
            Initialize(baseUri, uri);
        public string? ExternalDestination { get; private set; }
        protected override void NavigateToCore(string uri, bool forceLoad)
        {
            var destination = ToAbsoluteUri(uri).AbsoluteUri;
            if (destination.StartsWith(BaseUri, StringComparison.Ordinal))
                Uri = destination;
            else
                ExternalDestination = destination;
        }
        protected override void NavigateToCore(string uri, NavigationOptions options) => NavigateToCore(uri, options.ForceLoad);
    }

    private sealed class PendingAuthentication : IConsoleBrowserAuthentication
    {
        public Task<Uri?> SignOutAsync(CancellationToken cancellationToken = default) => Task.FromResult<Uri?>(null);
        public bool SupportsPasswordSignIn { get; init; } = true;
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? Password { get; private set; }
        public Task SignInAsync(string password, CancellationToken cancellationToken = default)
        {
            Password = password;
            return Completion.Task;
        }
    }
}
