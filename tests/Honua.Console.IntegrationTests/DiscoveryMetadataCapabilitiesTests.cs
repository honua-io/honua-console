using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class DiscoveryMetadataCapabilitiesTests
{
    private static readonly DiscoveryMetadataResponse ServiceInitial = new()
    {
        Etag = "svc-rev-1",
        EntityId = "svc-parcels",
        Title = "County Parcels",
        Description = "Tax parcels",
        Keywords = ["parcels"],
        License = "CC-BY-4.0",
        Attribution = "County GIS",
        Publisher = "County Geospatial Office",
        Fees = "No fee for public access",
        AccessConstraints = "Attribution required",
        ContactPoint = new DiscoveryContactPoint
        {
            Name = "GIS Desk",
            Email = "gis@example.org",
            Url = "https://gis.example.org/contact",
            Phone = "+1 (555) 010-2000",
        },
        AffectedPublications = [new("pub-wms", "parcels", "0")]
    };

    [Fact]
    public void ReadServiceDiscovery_LoadsGovernanceFeesConstraintsAndContactFields()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(new StubCapabilitiesClient(ServiceInitial));
        var component = RenderServiceEditor(context);

        component.WaitForAssertion(() => Assert.Equal("County Parcels", Value(component, "[data-discovery-title]")));
        Assert.Equal("CC-BY-4.0", Value(component, "[data-discovery-license]"));
        Assert.Equal("County GIS", Value(component, "[data-discovery-attribution]"));
        Assert.Equal("County Geospatial Office", Value(component, "[data-discovery-publisher]"));
        Assert.Equal("No fee for public access", Value(component, "[data-discovery-fees]"));
        Assert.Equal("Attribution required", Value(component, "[data-discovery-access-constraints]"));
        Assert.Equal("GIS Desk", Value(component, "[data-discovery-contact-name]"));
        Assert.Equal("gis@example.org", Value(component, "[data-discovery-contact-email]"));
        Assert.Equal("https://gis.example.org/contact", Value(component, "[data-discovery-contact-url]"));
        Assert.Equal("+1 (555) 010-2000", Value(component, "[data-discovery-contact-phone]"));
    }

    [Fact]
    public void SaveServiceDiscovery_ContactEmailAndCapabilitiesFields_SendsAndReadsBack()
    {
        using var context = new BunitContext();
        var client = new StubCapabilitiesClient(ServiceInitial, BuildUpdatedServiceResponse());
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(client);
        var component = RenderServiceEditor(context);

        ApplyUpdatedCapabilitiesInputs(component);
        component.Find("[data-discovery-save]").Click();

        component.WaitForAssertion(() => Assert.NotNull(client.LastWrite));
        AssertUpdatedWriteRequest(client.LastWrite!);
        Assert.Equal("ops@example.com", Value(component, "[data-discovery-contact-email]"));
        Assert.NotNull(component.Find("[data-discovery-saved]"));
    }

    [Fact]
    public void SaveServiceDiscovery_UnchangedGovernanceFields_OmittedFromRequest()
    {
        using var context = new BunitContext();
        var client = new StubCapabilitiesClient(ServiceInitial);
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(client);
        var component = RenderServiceEditor(context);

        component.Find("[data-discovery-title]").Change("Updated Parcels");
        component.Find("[data-discovery-save]").Click();

        component.WaitForAssertion(() => Assert.NotNull(client.LastWrite));
        Assert.Equal("Updated Parcels", client.LastWrite!.Title);
        Assert.Null(client.LastWrite.License);
        Assert.Null(client.LastWrite.Attribution);
        Assert.Null(client.LastWrite.Publisher);
        Assert.Null(client.LastWrite.Fees);
        Assert.Null(client.LastWrite.AccessConstraints);
        Assert.Null(client.LastWrite.ContactPoint);
    }

    [Fact]
    public void SaveServiceDiscovery_ClearedGovernanceAndContactFields_SendsEmptyClearValues()
    {
        using var context = new BunitContext();
        var client = new StubCapabilitiesClient(ServiceInitial);
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(client);
        var component = RenderServiceEditor(context);

        ClearAllCapabilitiesInputs(component);
        component.Find("[data-discovery-save]").Click();

        component.WaitForAssertion(() => Assert.NotNull(client.LastWrite));
        Assert.Equal(string.Empty, client.LastWrite!.License);
        Assert.Equal(string.Empty, client.LastWrite.Attribution);
        Assert.Equal(string.Empty, client.LastWrite.Publisher);
        Assert.Equal(string.Empty, client.LastWrite.Fees);
        Assert.Equal(string.Empty, client.LastWrite.AccessConstraints);
        Assert.NotNull(client.LastWrite.ContactPoint);
        Assert.Null(client.LastWrite.ContactPoint!.Name);
        Assert.Null(client.LastWrite.ContactPoint.Email);
        Assert.Null(client.LastWrite.ContactPoint.Url);
        Assert.Null(client.LastWrite.ContactPoint.Phone);
    }

    [Theory]
    [InlineData("[data-discovery-contact-email]", "not-an-email")]
    [InlineData("[data-discovery-contact-url]", "javascript:alert(1)")]
    [InlineData("[data-discovery-contact-url]", "https://user:pass@example.com")]
    [InlineData("[data-discovery-contact-url]", "https://example.com\\contact")]
    [InlineData("[data-discovery-contact-phone]", "call me maybe")]
    public void SaveServiceDiscovery_InvalidContactInput_BlocksSaveAndPreservesForm(string selector, string invalidValue)
    {
        using var context = new BunitContext();
        var client = new StubCapabilitiesClient(ServiceInitial);
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(client);
        var component = RenderServiceEditor(context);

        component.Find(selector).Change(invalidValue);
        component.Find("[data-discovery-save]").Click();

        Assert.NotNull(component.Find("[data-discovery-validation-error]"));
        Assert.Equal(invalidValue, Value(component, selector));
        Assert.Equal(0, client.Writes);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public void SaveServiceDiscovery_ServerError_ShowsErrorAndPreservesEditedForm(HttpStatusCode status)
    {
        using var context = new BunitContext();
        var issue = AdminEndpointIssueFactory.CreateIssue("PUT discovery", status);
        var client = new StubCapabilitiesClient(ServiceInitial, writeIssue: issue);
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(client);
        var component = RenderServiceEditor(context);

        component.Find("[data-discovery-contact-email]").Change("ops@example.com");
        component.Find("[data-discovery-fees]").Change("Updated fee schedule");
        component.Find("[data-discovery-save]").Click();

        component.WaitForAssertion(() => Assert.Contains(issue.State, component.Markup, StringComparison.Ordinal));
        Assert.Equal("ops@example.com", Value(component, "[data-discovery-contact-email]"));
        Assert.Equal("Updated fee schedule", Value(component, "[data-discovery-fees]"));
        Assert.Empty(component.FindAll("[data-discovery-saved]"));
    }

    [Fact]
    public void AgentSummary_TracksCapabilitiesAndContactEditsWithoutLeakingValues()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(new StubCapabilitiesClient(ServiceInitial));
        var summaries = new List<ConsoleAgentUnsavedSummary>();
        var component = context.Render<DiscoveryMetadataEditor>(p => p
            .Add(c => c.Address, DiscoveryMetadataAddress.ForService("parcels"))
            .Add(c => c.UnsavedChanged, summary => summaries.Add(summary)));

        component.Find("[data-discovery-contact-email]").Change("secret-ops@example.com");
        component.Find("[data-discovery-fees]").Change("Secret fee text");

        Assert.Equal(2, summaries[^1].ChangedFieldCount);
        Assert.DoesNotContain("secret-ops@example.com", JsonSerializer.Serialize(summaries));
        Assert.DoesNotContain("Secret fee text", JsonSerializer.Serialize(summaries));
    }

    [Fact]
    public async Task DiscoveryClient_WireSerialization_RoundTripsCapabilitiesFieldsAndOmitsNulls()
    {
        var handler = new WireCaptureHandler(ServiceInitial);
        using var http = new HttpClient(handler);
        using var client = new HonuaAdminOperateHttpClient(http, new(new Uri("https://server.example"), "test-key"));
        var address = DiscoveryMetadataAddress.ForService("parcels");

        var read = await client.ReadDiscoveryAsync(address);
        Assert.Equal("gis@example.org", read.Data!.ContactPoint!.Email);
        Assert.Equal("No fee for public access", read.Data.Fees);

        var write = await client.UpdateDiscoveryAsync(address, new()
        {
            Etag = read.Data.Etag,
            Title = read.Data.Title,
            Description = read.Data.Description,
            Keywords = read.Data.Keywords.ToArray(),
            License = "MIT",
            Fees = "No fee",
            AccessConstraints = "Public",
            ContactPoint = new DiscoveryContactPoint { Email = "ops@example.com", Phone = "+1 555-0100" }
        });

        Assert.NotNull(write.Data);
        using var payload = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("MIT", payload.RootElement.GetProperty("license").GetString());
        Assert.Equal("No fee", payload.RootElement.GetProperty("fees").GetString());
        Assert.Equal("Public", payload.RootElement.GetProperty("accessConstraints").GetString());
        Assert.Equal("ops@example.com", payload.RootElement.GetProperty("contactPoint").GetProperty("email").GetString());
        Assert.Equal("+1 555-0100", payload.RootElement.GetProperty("contactPoint").GetProperty("phone").GetString());
        Assert.False(payload.RootElement.TryGetProperty("attribution", out _));
        Assert.False(payload.RootElement.TryGetProperty("publisher", out _));
    }

    [Fact]
    public void RuntimeSettingsPage_RemainsReadOnly()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<IOperateTransitionDataSource>(new ReadOnlySettingsSource());

        var page = context.Render<OperateSettingsPage>();

        Assert.Empty(page.FindAll("input,select,textarea"));
        var settingsTabs = page.FindAll("[role='tablist'][aria-label='Server settings sections'] > button[role='tab']");
        Assert.NotEmpty(settingsTabs);
        Assert.Equal(settingsTabs.Count, page.FindAll("button").Count);

        var accessCards = page.Find("[data-settings-security-shortcuts]").TextContent;
        Assert.DoesNotContain("reset password", accessCards, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Add local users", accessCards, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("clone roles", accessCards, StringComparison.OrdinalIgnoreCase);
    }

    private static IRenderedComponent<DiscoveryMetadataEditor> RenderServiceEditor(BunitContext context) =>
        context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForService("parcels")));

    private static string? Value(IRenderedComponent<DiscoveryMetadataEditor> component, string selector) =>
        component.Find(selector).GetAttribute("value");

    private static DiscoveryMetadataResponse BuildUpdatedServiceResponse() => ServiceInitial with
    {
        Etag = "svc-rev-2",
        License = "MIT",
        Attribution = "City GIS",
        Publisher = "City Open Data",
        Fees = "Free for all",
        AccessConstraints = "Public domain",
        ContactPoint = new DiscoveryContactPoint
        {
            Name = "Operations Team",
            Email = "ops@example.com",
            Url = "https://ops.example.com",
            Phone = "+1 555-0199",
        },
    };

    private static void ApplyUpdatedCapabilitiesInputs(IRenderedComponent<DiscoveryMetadataEditor> component)
    {
        component.Find("[data-discovery-license]").Change("MIT");
        component.Find("[data-discovery-attribution]").Change("City GIS");
        component.Find("[data-discovery-publisher]").Change("City Open Data");
        component.Find("[data-discovery-fees]").Change("Free for all");
        component.Find("[data-discovery-access-constraints]").Change("Public domain");
        component.Find("[data-discovery-contact-name]").Change("Operations Team");
        component.Find("[data-discovery-contact-email]").Change("ops@example.com");
        component.Find("[data-discovery-contact-url]").Change("https://ops.example.com");
        component.Find("[data-discovery-contact-phone]").Change("+1 555-0199");
    }

    private static void ClearAllCapabilitiesInputs(IRenderedComponent<DiscoveryMetadataEditor> component)
    {
        foreach (var selector in new[]
        {
            "[data-discovery-license]", "[data-discovery-attribution]", "[data-discovery-publisher]",
            "[data-discovery-fees]", "[data-discovery-access-constraints]", "[data-discovery-contact-name]",
            "[data-discovery-contact-email]", "[data-discovery-contact-url]", "[data-discovery-contact-phone]"
        })
        {
            component.Find(selector).Change(string.Empty);
        }
    }

    private static void AssertUpdatedWriteRequest(DiscoveryMetadataUpdateRequest write)
    {
        Assert.Equal("svc-rev-1", write.Etag);
        Assert.Equal("MIT", write.License);
        Assert.Equal("City GIS", write.Attribution);
        Assert.Equal("City Open Data", write.Publisher);
        Assert.Equal("Free for all", write.Fees);
        Assert.Equal("Public domain", write.AccessConstraints);
        Assert.Equal("Operations Team", write.ContactPoint!.Name);
        Assert.Equal("ops@example.com", write.ContactPoint.Email);
        Assert.Equal("https://ops.example.com", write.ContactPoint.Url);
        Assert.Equal("+1 555-0199", write.ContactPoint.Phone);
    }

    private sealed class StubCapabilitiesClient(
        DiscoveryMetadataResponse initial,
        DiscoveryMetadataResponse? writeResponse = null,
        HonuaAdminEndpointIssue? writeIssue = null) : IHonuaDiscoveryMetadataClient
    {
        public DiscoveryMetadataUpdateRequest? LastWrite { get; private set; }
        public int Writes { get; private set; }

        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> ReadDiscoveryAsync(
            DiscoveryMetadataAddress address, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<DiscoveryMetadataResponse>.FromData(initial));

        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> UpdateDiscoveryAsync(
            DiscoveryMetadataAddress address, DiscoveryMetadataUpdateRequest request, CancellationToken cancellationToken = default)
        {
            LastWrite = request;
            Writes++;
            return Task.FromResult(writeIssue is not null
                ? HonuaAdminEndpointResult<DiscoveryMetadataResponse>.FromIssue(writeIssue)
                : HonuaAdminEndpointResult<DiscoveryMetadataResponse>.FromData(writeResponse ?? initial));
        }
    }

    private sealed class WireCaptureHandler(DiscoveryMetadataResponse payload) : HttpMessageHandler
    {
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { success = true, data = payload })
            };
        }
    }

    private sealed class ReadOnlySettingsSource : IOperateTransitionDataSource
    {
        public Task<OperateSettingsView> GetSettingsViewAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateSettingsView([new("api", "Server", "Admin API", "1", "Runtime", false, "None", "/api/v1/admin/version")], []));
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
