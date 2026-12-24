using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ServiceAccessPolicySaveTests
{
    private static readonly HonuaAdminAccessPolicyResponse StoredPolicy = new()
    {
        AllowAnonymous = true,
        AllowAnonymousWrite = false,
        AllowedRoles = ["viewer"],
        AllowedWriteRoles = ["editor"],
    };

    [Theory]
    [InlineData("[data-allow-anonymous]", "off", """{"expectedMetadataEtag":"\"v1\"","allowAnonymous":false}""")]
    [InlineData("[data-allowed-role-option='editor']", "on", """{"expectedMetadataEtag":"\"v1\"","allowedRoles":["editor","viewer"]}""")]
    [InlineData("[data-allowed-write-role-option='editor']", "off", """{"expectedMetadataEtag":"\"v1\"","allowedWriteRoles":[]}""")]
    public void SaveSendsOnlyTheEditedFieldAndTheSettingsVersion(string control, string edit, string expected)
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);

        page.Find(control).Change(edit == "on");
        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => AssertJson(expected, Assert.Single(server.Saves)));
    }

    [Fact]
    public void SaveComparesWithTheTagTheServerSentWhenAProxyWeakenedIt()
    {
        using var server = new SettingsServer(StoredPolicy) { WeakensTags = true };
        using var context = CreateContext(server);
        var page = Render(context);

        page.Find("[data-allow-anonymous]").Change(false);
        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => Assert.False(server.Policy.AllowAnonymous));
    }

    [Fact]
    public void SaveOverNewerSettingsKeepsBothSetsOfChangesAndAsksForReview()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        AddWriteRole(page, "gis-analyst");
        server.Replace(StoredPolicy with { AllowAnonymous = false, AllowedWriteRoles = ["publisher"] });

        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => Assert.Equal("Not allowed", page.Find("[data-current-anonymous-read]").TextContent));
        Assert.Equal("publisher", page.Find("[data-current-write-roles]").TextContent);
        Assert.Equal(["publisher"], server.Policy.AllowedWriteRoles);
        Assert.False(page.Find("[data-allow-anonymous]").HasAttribute("checked"));
        Assert.Equal(["gis-analyst", "publisher"], WriteRoles(page));

        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => Assert.Equal(["gis-analyst", "publisher"], server.Policy.AllowedWriteRoles));
        AssertJson("""{"expectedMetadataEtag":"\"v2\"","allowedWriteRoles":["gis-analyst","publisher"]}""", server.Saves[^1]);
        Assert.False(server.Policy.AllowAnonymous);
        Assert.Empty(page.FindAll("[data-current-access]"));
    }

    [Fact]
    public void SavingProtocolsKeepsRoleEditsOnTopOfNewerRolesAndAsksForReview()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        AddWriteRole(page, "gis-analyst");
        server.Replace(StoredPolicy with { AllowedWriteRoles = ["publisher"] });

        page.Find("[data-save-protocols]").Click();

        page.WaitForAssertion(() => Assert.Equal("publisher", page.Find("[data-current-write-roles]").TextContent));
        Assert.Equal(["gis-analyst", "publisher"], WriteRoles(page));
        page.Find("[data-save-access]").Click();
        page.WaitForAssertion(() => Assert.Equal(["gis-analyst", "publisher"], server.Policy.AllowedWriteRoles));
    }

    [Fact]
    public async Task SavingProtocolsDuringAReviewKeepsTheReviewOpen()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        AddWriteRole(page, "gis-analyst");
        server.Replace(StoredPolicy with { AllowedWriteRoles = ["publisher"] });
        await page.Find("[data-save-access]").ClickAsync(new());
        Assert.Single(page.FindAll("[data-current-access]"));

        await page.Find("[data-save-protocols]").ClickAsync(new());

        Assert.Equal("publisher", page.Find("[data-current-write-roles]").TextContent);
        Assert.Equal(["gis-analyst", "publisher"], WriteRoles(page));
    }

    [Fact]
    public void AnonymousWriteClosedMeanwhileIsNotReopenedByAnotherEdit()
    {
        using var server = new SettingsServer(StoredPolicy with { AllowAnonymousWrite = true });
        using var context = CreateContext(server);
        var page = Render(context);
        AddWriteRole(page, "gis-analyst");
        server.Replace(StoredPolicy);

        page.Find("[data-save-access]").Click();
        page.WaitForAssertion(() => Assert.Equal("Not allowed", page.Find("[data-current-anonymous-write]").TextContent));
        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => Assert.Contains("gis-analyst", server.Policy.AllowedWriteRoles));
        Assert.False(server.Policy.AllowAnonymousWrite);
    }

    [Fact]
    public void OpeningAnonymousWriteAfterTheReviewAsksForConfirmationAgain()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        page.Find("[data-allow-anonymous-write]").Change(true);
        server.Replace(StoredPolicy with { AllowedRoles = [] });

        page.Find("[data-save-access]").Click();
        ConfirmDialog(page);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-current-access]")));
        page.Find("[data-save-access]").Click();

        Assert.Single(server.Saves);
        ConfirmDialog(page);
        page.WaitForAssertion(() => Assert.True(server.Policy.AllowAnonymousWrite));
    }

    [Fact]
    public void UnreadableCurrentSettingsLeaveTheFormAndTheStoredPolicyAsTheyWere()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        AddWriteRole(page, "gis-analyst");
        server.Replace(StoredPolicy with { AllowAnonymous = false });
        server.RefusesReads = true;
        page.Find("#service-access-tab").Click();

        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => Assert.Contains("could not be read", page.Find("[data-config-result]").TextContent, StringComparison.Ordinal));
        Assert.Contains("gis-analyst", WriteRoles(page));
        Assert.False(server.Policy.AllowAnonymous);
        Assert.DoesNotContain("gis-analyst", server.Policy.AllowedWriteRoles);
    }

    [Fact]
    public async Task RoleEditDuringAFailedReadOfCurrentSettingsKeepsTheExplanation()
    {
        using var server = new SettingsServer(StoredPolicy);
        using var context = CreateContext(server);
        var page = Render(context);
        page.Find("#service-access-tab").Click();
        server.Replace(StoredPolicy with { AllowAnonymous = false });
        server.RefusesReads = true;
        server.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var save = page.Find("[data-save-access]").ClickAsync(new());
        page.WaitForAssertion(() => Assert.Contains("nothing was saved", page.Find("[data-config-result]").TextContent, StringComparison.Ordinal));
        AddWriteRole(page, "gis-analyst");
        server.ReadGate.SetResult();
        await save;

        Assert.Contains("could not be read", page.Find("[data-config-result]").TextContent, StringComparison.Ordinal);
        Assert.Contains("gis-analyst", WriteRoles(page));
    }

    [Fact]
    public void SettingsWithoutAVersionAreNotSaved()
    {
        using var server = new SettingsServer(StoredPolicy) { OmitsTags = true };
        using var context = CreateContext(server);
        var page = Render(context);
        page.Find("#service-access-tab").Click();

        page.Find("[data-allow-anonymous]").Change(false);
        page.Find("[data-save-access]").Click();

        Assert.Contains("did not report the version", page.Find("[data-config-result]").TextContent, StringComparison.Ordinal);
        Assert.Empty(server.Saves);
        Assert.False(page.Find("[data-allow-anonymous]").HasAttribute("checked"));
    }

    [Fact]
    public void FirstPolicyOfAServiceStatesEveryValue()
    {
        using var server = new SettingsServer(policy: null);
        using var context = CreateContext(server);
        var page = Render(context);

        AddWriteRole(page, "editor");
        page.Find("[data-save-access]").Click();

        page.WaitForAssertion(() => AssertJson(
            """{"expectedMetadataEtag":"\"v1\"","allowAnonymous":false,"allowAnonymousWrite":false,"allowedRoles":[],"allowedWriteRoles":["editor"]}""",
            Assert.Single(server.Saves)));
    }

    private static void AddWriteRole(IRenderedComponent<OperateServiceDetailPage> page, string role)
    {
        page.Find("[data-allowed-write-roles-custom]").Input(role);
        page.Find("[data-allowed-write-roles-add]").Click();
    }

    private static string[] WriteRoles(IRenderedComponent<OperateServiceDetailPage> page) =>
        page.FindAll("[data-allowed-write-role-pill]").Select(pill => pill.GetAttribute("data-allowed-write-role-pill")!).ToArray();

    private static void ConfirmDialog(IRenderedComponent<OperateServiceDetailPage> page) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Allow anonymous write").Click();

    private static void AssertJson(string expected, string actual)
    {
        using var expectedDocument = JsonDocument.Parse(expected);
        using var actualDocument = JsonDocument.Parse(actual);
        Assert.True(JsonElement.DeepEquals(expectedDocument.RootElement, actualDocument.RootElement), actual);
    }

    private static IRenderedComponent<OperateServiceDetailPage> Render(BunitContext context)
    {
        var page = context.Render<OperateServiceDetailPage>(parameters => parameters.Add(p => p.ServiceName, "roads"));
        page.WaitForAssertion(() => Assert.False(page.Find("[data-save-access]").HasAttribute("disabled")));
        return page;
    }

    private static BunitContext CreateContext(SettingsServer server)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<IOperateTransitionDataSource>(new RoadsDataSource());
        var client = new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://honua.test")));
        context.Services.AddSingleton<IServiceConfigurationOperation>(new HonuaServerServiceConfigurationOperation(client));
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }

    // Keeps a policy and its version the way the settings and access-policy routes do.
    private sealed class SettingsServer(HonuaAdminAccessPolicyResponse? policy) : HttpMessageHandler
    {
        private int _version = 1;

        public HonuaAdminAccessPolicyResponse Policy { get; private set; } = policy ?? new();

        public List<string> Saves { get; } = [];

        public bool WeakensTags { get; init; }

        public bool OmitsTags { get; init; }

        public bool RefusesReads { get; set; }

        public TaskCompletionSource? ReadGate { get; set; }

        private bool HasPolicy { get; set; } = policy is not null;

        private string Tag => $"\"v{_version}\"";

        public void Replace(HonuaAdminAccessPolicyResponse replacement)
        {
            Policy = replacement;
            HasPolicy = true;
            _version++;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                await (ReadGate?.Task ?? Task.CompletedTask);
                return RefusesReads ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Settings();
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/protocols", StringComparison.Ordinal))
            {
                _version++;
                return Settings();
            }

            Saves.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var change = JsonSerializer.Deserialize<HonuaAdminUpdateAccessPolicyRequest>(Saves[^1], JsonSerializerOptions.Web)!;
            if (change.ExpectedMetadataEtag is { } expected && expected != Tag)
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }

            Replace(new()
            {
                AllowAnonymous = change.AllowAnonymous ?? Policy.AllowAnonymous,
                AllowAnonymousWrite = change.AllowAnonymousWrite ?? Policy.AllowAnonymousWrite,
                AllowedRoles = change.AllowedRoles ?? Policy.AllowedRoles,
                AllowedWriteRoles = change.AllowedWriteRoles ?? Policy.AllowedWriteRoles,
            });
            return Settings();
        }

        private HttpResponseMessage Settings()
        {
            var data = new HonuaAdminServiceSettingsResponse
            {
                ServiceName = "roads",
                EnabledProtocols = ["FeatureServer"],
                AccessPolicy = HasPolicy ? Policy : null,
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { success = true, data }) };
            if (!OmitsTags)
            {
                response.Headers.TryAddWithoutValidation("ETag", WeakensTags ? $"W/{Tag}" : Tag);
            }

            return response;
        }
    }

    private sealed class RoadsDataSource : IOperateTransitionDataSource
    {
        private static readonly OperateServiceDetail Roads = new("roads", "Roads", "FeatureServer", "Running", "honua-server", [], [], []);

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], [Roads], [], []));

        public Task<OperateServicesView> GetServiceViewAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateServicesView([Roads], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(Roads);
    }
}
