using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.IntegrationTests;

public sealed class DiscoveryCustomFieldsTests
{
    private const string InvalidTextModule = "./_content/Honua.Console.Shell/input-validity.js";

    private const string Metadata = """
        {"success":true,"data":{"etag":"revision-1","entityId":"roads","title":"Roads","keywords":[],
         "customFields":{"tags":["paved"],"assetCount":9007199254740993,"legacyCode":"R-17"},
         "customFieldSchemas":[
           {"name":"department","title":"Department","type":"enum","required":true,"allowedValues":["Planning","Roads"]},
           {"name":"reviewYear","title":"Review year","type":"number","required":false},
           {"name":"tags","title":"Tags","type":"stringList","required":false},
           {"name":"assetCount","title":"Asset count","type":"number","required":false}]}}
        """;

    [Fact]
    public void DeclaredFieldsAreEditableAndSavedWithTheirTypes()
    {
        var server = new MetadataServer();
        using var context = Context(server);
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-custom='department']")));
        Assert.Contains("required", editor.Find("[data-discovery-custom-field='department']").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("paved", editor.Find("[data-discovery-custom='tags']").GetAttribute("value"));

        editor.Find("[data-discovery-custom='department']").Change("Roads");
        editor.Find("[data-discovery-custom='reviewYear']").Change("2026");
        editor.Find("[data-discovery-save]").Click();

        editor.WaitForAssertion(() => Assert.NotNull(server.SavedBody));
        var custom = JsonDocument.Parse(server.SavedBody!).RootElement.GetProperty("customFields");
        Assert.Equal("Roads", custom.GetProperty("department").GetString());
        Assert.Equal(2026, custom.GetProperty("reviewYear").GetInt32());
        Assert.Equal(["paved"], custom.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()));
        Assert.Equal("9007199254740993", custom.GetProperty("assetCount").GetRawText());
        Assert.Equal("R-17", custom.GetProperty("legacyCode").GetString());
    }

    [Fact]
    public void ASaveThatLeavesCustomFieldsAloneDoesNotSendThem()
    {
        var server = new MetadataServer(Metadata.Replace("\"customFields\":{", "\"customFields\":{\"department\":\"Planning\",", StringComparison.Ordinal));
        using var context = Context(server);
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-custom='department']")));

        editor.Find("[data-discovery-title]").Change("Roads and bridges");
        editor.Find("[data-discovery-save]").Click();

        editor.WaitForAssertion(() => Assert.NotNull(server.SavedBody));
        Assert.False(JsonDocument.Parse(server.SavedBody!).RootElement.TryGetProperty("customFields", out _));
    }

    [Fact]
    public void AnEmptyRequiredFieldIsNamedBeforeSaving()
    {
        var server = new MetadataServer();
        using var context = Context(server);
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-title]")));

        editor.Find("[data-discovery-title]").Change("Roads and bridges");
        editor.Find("[data-discovery-save]").Click();

        Assert.Contains("Department", editor.Find("[data-discovery-validation-error]").TextContent, StringComparison.Ordinal);
        Assert.Null(server.SavedBody);
    }

    [Fact]
    public void TextTheBrowserRejects_IsNamedOnItsFieldAndBlocksTheSave()
    {
        var server = new MetadataServer(Metadata.Replace("\"customFields\":{", "\"customFields\":{\"department\":\"Planning\",\"reviewYear\":2024,", StringComparison.Ordinal));
        using var context = Context(server, "reviewYear");
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-custom='reviewYear']")));

        editor.Find("[data-discovery-custom='reviewYear']").Change("");
        editor.Find("[data-discovery-save]").Click();

        Assert.Equal("Review year must be a number.", editor.Find("[data-discovery-validation-error]").TextContent);
        Assert.Equal("Review year must be a number.", editor.Find("[data-discovery-custom-error='reviewYear']").TextContent);
        Assert.Null(server.SavedBody);
    }

    [Fact]
    public void NumbersThatCannotBeChecked_AreNotSaved()
    {
        var server = new MetadataServer(Metadata.Replace("\"customFields\":{", "\"customFields\":{\"department\":\"Planning\",", StringComparison.Ordinal));
        using var context = Context(server);
        context.JSInterop.SetupModule(InvalidTextModule)
            .Setup<string[]>("fieldsToCorrect", _ => true).SetException(new JSException("The module failed."));
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-title]")));

        editor.Find("[data-discovery-title]").Change("Roads and bridges");
        editor.Find("[data-discovery-save]").Click();

        Assert.Contains("nothing was saved", editor.Find("[data-discovery-validation-error]").TextContent, StringComparison.Ordinal);
        Assert.Null(server.SavedBody);
    }

    [Fact]
    public void StoredTimestampInDateField_IsShownAsTextAndPreservedWhenUnchanged()
    {
        const string timestamp = "2026-01-15T12:30:00Z";
        const string dateMetadata = """
            {"success":true,"data":{"etag":"revision-1","entityId":"roads","title":"Roads","keywords":[],
             "customFields":{"surveyDate":"2026-01-15T12:30:00Z"},
             "customFieldSchemas":[
               {"name":"surveyDate","title":"Survey date","type":"date","required":false}]}}
            """;
        var server = new MetadataServer(dateMetadata);
        using var context = Context(server);
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-custom='surveyDate']")));

        var input = editor.Find("[data-discovery-custom='surveyDate']");
        Assert.Equal("text", input.GetAttribute("type"));
        Assert.Equal(timestamp, input.GetAttribute("value"));
        Assert.NotEmpty(editor.FindAll("[data-discovery-date-raw-note='surveyDate']"));

        editor.Find("[data-discovery-title]").Change("Roads and bridges");
        editor.Find("[data-discovery-save]").Click();

        editor.WaitForAssertion(() => Assert.NotNull(server.SavedBody));
        Assert.False(JsonDocument.Parse(server.SavedBody!).RootElement.TryGetProperty("customFields", out _));
    }

    [Fact]
    public void PlainDateInDateField_UsesDateInputWithoutRawNote()
    {
        const string dateMetadata = """
            {"success":true,"data":{"etag":"revision-1","entityId":"roads","title":"Roads","keywords":[],
             "customFields":{"surveyDate":"2026-01-15"},
             "customFieldSchemas":[
               {"name":"surveyDate","title":"Survey date","type":"date","required":false}]}}
            """;
        var server = new MetadataServer(dateMetadata);
        using var context = Context(server);
        var editor = context.Render<DiscoveryMetadataEditor>(p => p.Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(7)));
        editor.WaitForAssertion(() => Assert.NotEmpty(editor.FindAll("[data-discovery-custom='surveyDate']")));

        var input = editor.Find("[data-discovery-custom='surveyDate']");
        Assert.Equal("date", input.GetAttribute("type"));
        Assert.Equal("2026-01-15", input.GetAttribute("value"));
        Assert.Empty(editor.FindAll("[data-discovery-date-raw-note='surveyDate']"));
    }

    private static BunitContext Context(MetadataServer server, params string[] fieldsWithInvalidText)
    {
        var context = new BunitContext();
        context.JSInterop.SetupModule(InvalidTextModule)
            .Setup<string[]>("fieldsToCorrect", _ => true).SetResult(fieldsWithInvalidText);
        context.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(
            new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://server.example/"))));
        return context;
    }

    private sealed class MetadataServer(string metadata = Metadata) : HttpMessageHandler
    {
        public string? SavedBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Put) SavedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(metadata, Encoding.UTF8, "application/json") };
        }
    }
}
