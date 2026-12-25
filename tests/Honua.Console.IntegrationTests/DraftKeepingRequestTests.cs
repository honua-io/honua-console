using System.Net;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Web.Runtime;
using static Honua.Console.IntegrationTests.BrowserApiTransportTests;

namespace Honua.Console.IntegrationTests;

public sealed class DraftKeepingRequestTests
{
    private static readonly Uri Server = new("https://honua.example/");

    private static readonly Dictionary<string, Func<SignedInConsole, Task>> StoresNothing = new()
    {
        ["test of a new connection"] = console => console.Admin.TestDraftConnectionAsync(NewConnection),
        ["test of a stored connection"] = console => console.Admin.TestConnectionAsync("conn-1"),
        ["test of a sign-in provider"] = console => console.Admin.TestOidcProviderAsync(Guid.NewGuid()),
        ["service discovery"] = console => console.Admin.DiscoverExternalServiceAsync("https://maps.example/rest/services"),
        ["file preview"] = console => console.Admin.PreviewImportFileAsync([1], "parcels.csv", console.Authority),
        ["test of an alert rule"] = console => console.AlertRules.TestRuleAsync(new AlertRuleRequest()),
        ["check of allowed actions"] = console => new HonuaConsoleContentHttpClient(console.Http, new(Server)).CheckActionsAsync(new()),
        ["form validation"] = console => new HonuaFormPackageHttpClient(console.Http, new(Server)).ValidateAsync("inspection", 2),
        ["workflow validation"] = console => new HttpWorkflowPackageApiClient(console.Http, new(Server)).ValidateVersionAsync("nightly", 3),
        ["workflow dry run"] = console => new HttpWorkflowPackageApiClient(console.Http, new(Server)).DryRunVersionAsync("nightly", 3),
        ["rollback plan"] = console => new HonuaTemporalHttpClient(console.Http, new(Server)).PlanRollbackAsync("parcels", 1, new()),
    };

    private static readonly Dictionary<string, Func<SignedInConsole, Task>> Stores = new()
    {
        ["new connection"] = console => console.Admin.CreateConnectionAsync(NewConnection),
        ["changed connection"] = console => console.Admin.UpdateConnectionAsync("test", new() { Description = "Parcels" }),
        ["new alert rule"] = console => console.AlertRules.SaveRuleAsync(null, new AlertRuleRequest()),
        ["form publication"] = console => new HonuaFormPackageHttpClient(console.Http, new(Server)).PublishAsync("validate", 2),
        ["rollback"] = console => new HonuaTemporalHttpClient(console.Http, new(Server)).ExecuteRollbackAsync("parcels", 1, new()),
    };

    private static HonuaAdminCreateConnectionRequest NewConnection => new() { Name = "parcels" };

    public static TheoryData<string> RequestsThatStoreNothing => [.. StoresNothing.Keys];

    public static TheoryData<string> RequestsThatStore => [.. Stores.Keys];

    [Theory]
    [MemberData(nameof(RequestsThatStoreNothing))]
    public Task ARequestThatStoresNothingKeepsTheDraft(string request) => AssertDraftsDropped(StoresNothing[request], 0);

    [Theory]
    [MemberData(nameof(RequestsThatStore))]
    public Task ASaveStillDropsTheDraft(string request) => AssertDraftsDropped(Stores[request], 1);

    private static async Task AssertDraftsDropped(Func<SignedInConsole, Task> send, int dropped)
    {
        using var console = new SignedInConsole();

        await send(console);

        Assert.Equal(1, console.Sent);
        Assert.Equal(dropped, console.DraftsDropped);
    }

    private sealed class SignedInConsole : HttpMessageHandler
    {
        public SignedInConsole()
        {
            var session = new ConsoleBrowserSession();
            session.Set(Principal(), new ConsoleSessionCredentials(AccessToken: "operator-token", ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5)));
            session.WorkSettled += () => DraftsDropped++;
            Authority = session.CaptureAuthority(Server)!;
            Http = new HttpClient(new BrowserApiHandler(new(Server, new Uri("https://other.example/console/")), session, BrowserApiAccess.Authenticated)
            {
                InnerHandler = this
            })
            { BaseAddress = Server };
        }

        public HttpClient Http { get; }

        public string Authority { get; }

        public int Sent { get; private set; }

        public int DraftsDropped { get; private set; }

        public HonuaAdminOperateHttpClient Admin => new(Http, new(Server));

        public HttpConsoleAlertRulesClient AlertRules => new(Http, new InMemoryConsoleEnvironmentProfileStore([Profile]));

        private static ConsoleEnvironmentProfile Profile => new()
        {
            Id = "local",
            DisplayName = "Local",
            ServerBaseUri = Server,
            Account = new ConsoleAccountBinding { AuthMode = ConsoleAccountAuthMode.AccountRbac, AccountId = "operator" },
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
        }
    }
}
