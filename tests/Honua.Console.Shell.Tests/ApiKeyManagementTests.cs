using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed partial class ApiKeyManagementTests
{
    [Fact]
    public void EmptyListAndCreateRevealTheSecretOnlyUntilDismissed()
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.Contains("No API keys", page.Markup));
        V4PagePreview.Capture("api-keys-empty", page.Markup);
        page.Find("#api-key-name").Change("Reporting app");
        page.Find("#api-key-permissions").Input("admin:read, services:read");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Equal("one-time-secret", page.Find("#api-key-secret").GetAttribute("value")));
        Assert.Equal("operator-a", fixture.Handler.Binding);
        using var body = JsonDocument.Parse(fixture.Handler.Body!);
        Assert.Equal("Reporting app", body.RootElement.GetProperty("name").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("permissions").GetArrayLength());
        V4PagePreview.Capture("api-keys-created", page.Markup);
        page.FindAll("button").Single(button => button.TextContent == "I saved the key").Click();
        Assert.DoesNotContain("one-time-secret", page.Markup);
        Assert.Contains("Reporting app", page.Markup);
        V4PagePreview.Capture("api-keys-list", page.Markup);
    }

    [Fact]
    public void PopulatedListExposesNamedColumnHeaders()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.Equal(["Name", "Kind", "Prefix", "Permissions", "Restrictions", "Last Used", "Expires", "Status", "Actions"], page.FindAll("thead th").Select(header => header.TextContent)));
        Assert.All(page.FindAll("thead th"), header => Assert.Equal("col", header.GetAttribute("scope")));
        V4PagePreview.Capture("api-keys-headers", page.Markup);
    }

    [Fact]
    public void RevocationNeedsConfirmationAndUsesTheOriginalKeyId()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.FindAll("button").Single(button => button.TextContent.StartsWith("Revoke")).Click();
        Assert.Equal(0, fixture.Handler.Mutations);
        Assert.Contains("Applications using this key will lose access", page.Markup);
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        Assert.EndsWith($"/{Fixture.KeyId:D}/revoke", fixture.Handler.Path);
        page.WaitForAssertion(() => Assert.Contains("revoked", page.Markup));
        Assert.Empty(page.FindAll("[data-apikey-rotate]"));
        Assert.Empty(page.FindAll("[data-apikey-restrictions]"));
        Assert.Empty(page.FindAll("[data-apikey-revoke]"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, OperateSectionStatus.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable, OperateSectionStatus.Unavailable)]
    [InlineData(HttpStatusCode.NotFound, OperateSectionStatus.Unsupported)]
    public void ReadFailureUsesSharedStatusAndDoesNotInventAnEmptyList(HttpStatusCode response, OperateSectionStatus expected)
    {
        using var fixture = new Fixture();
        fixture.Handler.Status = response;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.Equal(expected, page.FindComponent<OperateSectionStatusPanel>().Instance.Status));
        Assert.Single(page.FindAll(".operate-status-panel h2"));
        Assert.Empty(page.FindAll("form"));
        Assert.DoesNotContain("No API keys", page.Markup);
        V4PagePreview.Capture("api-keys-denied", page.Markup);
    }

    [Fact]
    public async Task EnvironmentChangeDuringCreateDiscardsTheSecretAndRequiresRefresh()
    {
        using var fixture = new Fixture();
        var completion = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.Pending = completion.Task;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("#api-key-name").Change("Reporting app");
        page.Find("#api-key-permissions").Input("admin:read");
        var submit = page.Find("form").SubmitAsync();
        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        fixture.Authority.Current = false;
        completion.SetResult(ApiHandler.Json(new { success = true, data = new { apiKey = Fixture.Key, key = "must-not-display" } }));
        await submit;
        page.WaitForAssertion(() => Assert.Contains("Target changed", page.Markup));
        Assert.DoesNotContain("must-not-display", page.Markup);
        Assert.Empty(page.FindAll("form"));
        Assert.Empty(page.FindAll("[data-apikey-needs-refresh]"));
    }

    [Fact]
    public void CustomExpiryWithoutADateIsRefusedBeforeAnyRequest()
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.WaitForAssertion(() => Assert.Contains("No API keys", page.Markup));
        page.Find("#api-key-name").Change("Reporting app");
        page.Find("#api-key-permissions").Input("admin:read");
        page.Find("[data-apikey-expiry-preset]").Change("custom");
        page.Find("form").Submit();
        Assert.Contains("Choose an expiry date.", page.Markup);
        Assert.Equal(0, fixture.Handler.Mutations);
    }

    [Fact]
    public void FailedWriteRequiresReadingTheListBeforeAnotherAttempt()
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        fixture.Handler.WriteStatus = HttpStatusCode.ServiceUnavailable;
        page.Find("#api-key-name").Change("Reporting app");
        page.Find("#api-key-permissions").Input("admin:read");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-apikey-needs-refresh]")));
        Assert.Empty(page.FindComponents<OperateSectionStatusPanel>());
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
        page.Find("form").Submit();
        Assert.Equal(1, fixture.Handler.Mutations);

        fixture.Handler.WriteStatus = HttpStatusCode.OK;
        page.Find("[data-apikey-refresh]").Click();
        page.WaitForAssertion(() => Assert.False(page.Find("button[type=submit]").HasAttribute("disabled")));
        Assert.Equal("Reporting app", page.Find("#api-key-name").GetAttribute("value"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public void TheFormSendsTheSameKeyAgainAfterARefusedCreate(HttpStatusCode refusal)
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        fixture.Handler.WriteStatus = refusal;
        page.Find("[data-apikey-ip-input]").Input("203.0.113.0/24");
        FillAndSubmit(page);
        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        var refused = fixture.Handler.Body;

        Assert.False(page.Find("button[type=submit]").HasAttribute("disabled"));
        Assert.Equal("Reporting app", page.Find("#api-key-name").GetAttribute("value"));
        fixture.Handler.WriteStatus = HttpStatusCode.OK;
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#api-key-secret")));
        Assert.Equal(["203.0.113.0/24"], fixture.Handler.Sent("allowedIpRanges"));
        Assert.Equal(refused, fixture.Handler.Body);
    }

    [Fact]
    public void AddedAndTypedRestrictionsAreSentWithTheNewKey()
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("[data-apikey-referrer-input]").Input("https://a.example.com");
        Assert.Equal(string.Empty, page.Find("[data-apikey-referrer-input]").GetAttribute("form"));
        page.Find("[data-apikey-referrer-input]").KeyDown("Enter");
        Assert.Single(page.FindAll("[data-apikey-referrer-pill]"));
        page.Find("[data-apikey-referrer-input]").Input("https://b.example.com");
        page.Find("[data-apikey-ip-input]").Input(" 203.0.113.0/24 ");

        FillAndSubmit(page);

        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        Assert.Equal(["https://a.example.com", "https://b.example.com"], fixture.Handler.Sent("allowedReferrers"));
        Assert.Equal(["203.0.113.0/24"], fixture.Handler.Sent("allowedIpRanges"));
    }

    [Theory]
    [InlineData("create")]
    [InlineData("rotate")]
    public void AnUnansweredSessionCheckHoldsTheKeyUntilTheNextCheck(string change)
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = change == "rotate";
        var page = fixture.Context.Render<OperateApiKeysPage>();
        fixture.Authority.ServerCheck = ConsoleAuthorityCheck.Unconfirmed;
        ChangeKey(page, change);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-apikey-secret-held]")));
        Assert.DoesNotContain("one-time-secret", page.Markup);
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        page.Find("[data-apikey-check-session]").Click();
        Assert.NotEmpty(page.FindAll("[data-apikey-secret-held]"));
        fixture.Authority.ServerCheck = ConsoleAuthorityCheck.Current;
        page.Find("[data-apikey-check-session]").Click();

        page.WaitForAssertion(() => Assert.Equal("one-time-secret", page.Find("#api-key-secret").GetAttribute("value")));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public void ReadingTheListAgainKeepsTheNewKeyOnThePage(HttpStatusCode read)
    {
        using var fixture = new Fixture();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        FillAndSubmit(page);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#api-key-secret")));
        fixture.Handler.Status = read;

        page.Find("[data-apikey-refresh]").Click();

        page.WaitForAssertion(() => Assert.False(page.Find("[data-apikey-refresh]").HasAttribute("disabled")));
        Assert.Equal("one-time-secret", page.Find("#api-key-secret").GetAttribute("value"));
        Assert.True(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
    }

    [Fact]
    public void RevokingAnotherKeyKeepsTheNewKeyOnThePage()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        fixture.Handler.CreatedKeyId = Guid.NewGuid();
        var page = fixture.Context.Render<OperateApiKeysPage>();
        FillAndSubmit(page);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#api-key-secret")));

        page.Find($"[data-apikey-revoke='{Fixture.KeyId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();

        page.WaitForAssertion(() => Assert.Contains("revoked", page.Markup));
        Assert.Equal("one-time-secret", page.Find("#api-key-secret").GetAttribute("value"));
    }

    [Theory]
    [InlineData("rotate")]
    [InlineData("revoke")]
    public void ARefusedKeyChangeCanBeRepeatedWithoutReadingTheListAgain(string change)
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("#api-key-name").Change("Next app");
        fixture.Handler.WriteStatus = HttpStatusCode.Conflict;
        ChangeKey(page, change);
        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        Assert.Empty(page.FindAll("[data-apikey-needs-refresh]"));
        Assert.Equal("Next app", page.Find("#api-key-name").GetAttribute("value"));
        fixture.Handler.WriteStatus = HttpStatusCode.OK;

        ChangeKey(page, change);

        page.WaitForAssertion(() => Assert.Equal(2, fixture.Handler.Mutations));
    }

    private static void ChangeKey(IRenderedComponent<OperateApiKeysPage> page, string change)
    {
        if (change == "create")
        {
            FillAndSubmit(page);
            return;
        }

        page.Find($"[data-apikey-{change}='{Fixture.KeyId}']").Click();
        page.Find("[data-console-confirm-accept]").Click();
    }

    private static void FillAndSubmit(IRenderedComponent<OperateApiKeysPage> page)
    {
        page.Find("#api-key-name").Change("Reporting app");
        page.Find("#api-key-permissions").Input("admin:read");
        page.Find("form").Submit();
    }

    [Fact]
    public void MissingBindingFailsClosed()
    {
        using var context = new BunitContext();
        AssertUnsupported(context.Render<OperateApiKeysPage>());
    }

    private static void AssertUnsupported(IRenderedComponent<OperateApiKeysPage> page)
    {
        Assert.Equal(OperateSectionStatus.Unsupported, page.FindComponent<OperateSectionStatusPanel>().Instance.Status);
        Assert.Equal(ConsoleStateTreatment.Informational, page.FindComponent<HonuaState>().Instance.Treatment);
        Assert.Single(page.FindAll(".operate-status-panel h2"));
        Assert.Empty(page.FindAll(".console-state-error"));
        Assert.Empty(page.FindAll("form"));
    }

    private static readonly Guid KeyId = Guid.Parse("f99f8453-9782-466a-848d-bb05f48672a0");
    private static AdminApiKeyResponse Key => KeyWith(KeyId);
    private static AdminApiKeyResponse KeyWith(Guid id) => new() { Id = id, Name = "Reporting app", KeyPrefix = "hn_test", Permissions = ["admin:read"], Status = "active" };

    private sealed class Fixture : IDisposable
    {
        public BunitContext Context { get; } = new();
        public ApiHandler Handler { get; } = new();
        public Authority Authority { get; } = new();
        public static Guid KeyId => ApiKeyManagementTests.KeyId;
        public static AdminApiKeyResponse Key => ApiKeyManagementTests.Key;
        private readonly HonuaAdminOperateHttpClient _client;

        public Fixture()
        {
            Context.JSInterop.Mode = JSRuntimeMode.Loose;
            var uri = new Uri("https://server.example");
            _client = new(new HttpClient(Handler), new(uri));
            Context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
            Context.Services.AddSingleton<IHonuaAdminOperateClient>(_client);
            Context.Services.AddSingleton<IConsoleAuthorityBindingValidator>(Authority);
        }
        public void Dispose() { Context.Dispose(); _client.Dispose(); }
    }

    private sealed class Authority : IConsoleAuthorityBindingValidator
    {
        public bool Current { get; set; } = true;
        public ConsoleAuthorityCheck ServerCheck { get; set; } = ConsoleAuthorityCheck.Current;
        public Task<ConsoleAuthorityCheck> CheckWithServerAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(ServerCheck);
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("operator-a");
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(Current && binding == "operator-a");
    }

    private sealed class ApiHandler : HttpMessageHandler
    {
        public bool HasKey { get; set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode WriteStatus { get; set; } = HttpStatusCode.OK;
        public Guid CreatedKeyId { get; set; } = KeyId;
        public string[] StoredIpRanges { get; set; } = [];
        public bool HasUnknownRestriction { get; set; }
        public Task<HttpResponseMessage>? Pending { get; set; }
        public int Mutations { get; private set; }
        public string? Binding { get; private set; }
        public string? Body { get; private set; }
        public string? Path { get; private set; }

        public string[] Sent(string property)
        {
            using var body = JsonDocument.Parse(Body!);
            return [.. body.RootElement.GetProperty(property).EnumerateArray().Select(value => value.GetString()!)];
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Options.TryGetValue(ConsoleAuthorityRequestOptions.Expected, out var binding);
            Binding = binding;
            Path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return Status == HttpStatusCode.OK ? Json(new { success = true, data = HasKey ? new[] { StoredKeyJson() } : [] }) : new(Status);
            Mutations++;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (Pending is not null) return await Pending;
            if (WriteStatus != HttpStatusCode.OK) return new(WriteStatus);
            if (Path.EndsWith("/restrictions", StringComparison.Ordinal)) return Json(new { success = true, data = Key });
            return Path.EndsWith("/revoke", StringComparison.Ordinal)
                ? Json(new
                {
                    success = true,
                    data = new AdminApiKeyResponse
                    {
                        Id = Key.Id,
                        Name = Key.Name,
                        KeyPrefix = Key.KeyPrefix,
                        Permissions = Key.Permissions,
                        Status = "revoked",
                        RevokedAt = DateTimeOffset.UtcNow
                    }
                })
                : Json(new { success = true, data = new { apiKey = KeyWith(CreatedKeyId), key = "one-time-secret" } });
        }

        private JsonObject StoredKeyJson()
        {
            var key = JsonSerializer.SerializeToNode(StoredKey, JsonSerializerOptions.Web)!.AsObject();
            if (HasUnknownRestriction) key["allowedRegions"] = new JsonArray("eu");
            return key;
        }

        private AdminApiKeyResponse StoredKey => new()
        {
            Id = Key.Id,
            Name = Key.Name,
            KeyPrefix = Key.KeyPrefix,
            Permissions = Key.Permissions,
            Status = Key.Status,
            AllowedIpRanges = StoredIpRanges,
        };

        public static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json")
        };
    }
}
