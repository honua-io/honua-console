using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed class ConnectionBySecretReferenceEditor : StoredDocumentEditor
{
    private string _path = string.Empty;

    public override string Name => "Connection that reads its host and port from a secret";

    public override IReadOnlyList<PageWrite> Covers => Writes<OperateConnectionDetailPage>("IConsoleConnectionCreateOperation.UpdateAsync");

    public override IReadOnlyList<AllowedDifference> AllowedDifferences => [new("$.updatedAt", "The server stamps every save.")];

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.description"];

    protected override string SaveButton => "[data-connection-edit-save]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync(_path);

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-edit-description]").Change("Moved to the new database");

    protected override async Task SeedAsync()
    {
        var created = await Server.SendAsync(HttpMethod.Post, "/api/v1/admin/connections/", new JsonObject
        {
            ["name"] = $"by_secret_{Guid.NewGuid():N}", ["description"] = "City database", ["provider"] = "postgis",
            ["secretReference"] = $"env:{EditorRoundTripFixture.DatabaseSecret}", ["secretType"] = "env",
            ["sslRequired"] = true, ["sslMode"] = "Require"
        });
        _path = $"/api/v1/admin/connections/{created["connectionId"]}";
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console)
    {
        var page = console.Render<OperateConnectionDetailPage>(parameters => parameters.Add(component => component.ConnectionId, _path.Split('/')[^1]));
        page.WaitForElement("[data-connection-edit-toggle]", Patience).Click();
        return page;
    }
}

internal sealed class ApiKeyLimitsEditor : StoredDocumentEditor
{
    private const string KeysPath = "/api/v1/admin/api-keys/";
    private string _id = string.Empty;

    public override string Name => "API key origin and address limits";

    public override IReadOnlyList<PageWrite> Covers => Writes<OperateApiKeysPage>("IHonuaAdminOperateClient.UpdateApiKeyRestrictionsAsync");

    public override IReadOnlyList<AllowedDifference> AllowedDifferences => [new("$.updatedAt", "The server stamps every save.")];

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.allowedReferrers"];

    protected override string SaveButton => "[data-edit-restrictions-save]";

    public override async Task<JsonNode> ReadAsync() =>
        (await Server.GetAsync(KeysPath)).AsArray().Single(key => (string?)key!["id"] == _id)!.DeepClone();

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-apikey-restrictions-modal] button[aria-label*='https://b.example']").Click();

    protected override async Task SeedAsync()
    {
        var created = await Server.SendAsync(HttpMethod.Post, KeysPath, JsonNode.Parse("""
            {"name":"round-trip","permissions":["admin:read"],"expiresAt":"2036-06-01T00:00:00Z",
             "allowedReferrers":["https://a.example","https://b.example"],"allowedIpRanges":["10.0.0.0/8","192.0.2.7"]}
            """));
        _id = (string)created["apiKey"]!["id"]!;
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console)
    {
        var page = console.Render<OperateApiKeysPage>();
        page.WaitForElement($"[data-apikey-restrictions='{_id}']", Patience).Click();
        return page;
    }
}

internal sealed class AlertRuleEditor : StoredDocumentEditor
{
    private const string RulesPath = "/api/v1/admin/alerts/rules";
    private string _id = string.Empty;

    public override string Name => "Alert rule";

    public override IReadOnlyList<PageWrite> Covers => Writes<OperateAlertRuleDetailPage>("IOperateAlertRulesDataSource.SaveRuleAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.ruleName"];

    protected override string SaveButton => "[data-rule-save]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync($"{RulesPath}/{_id}");

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-rule-name]").Change("Tall buildings");

    protected override async Task SeedAsync()
    {
        var layer = await SeededLayer.CreateAsync(Server);
        var created = await Server.SendAsync(HttpMethod.Post, RulesPath, new JsonObject
        {
            ["serviceId"] = layer.ServiceName, ["layerId"] = layer.LayerId, ["ruleName"] = "High buildings", ["triggerType"] = "threshold",
            ["conditionsJson"] = """{"field":"height","operator":">","value":12.5,"note":"kept"}""",
            ["cooldownSeconds"] = 90, ["severity"] = "critical", ["editionRequired"] = "pro",
            ["channels"] = new JsonArray("webhook", "email"), ["isActive"] = true
        });
        _id = created["ruleId"]!.ToString();
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateAlertRuleDetailPage>(page => page.Add(component => component.RuleId, _id));
}

internal abstract class PublicationEditor : StoredDocumentEditor
{
    private const string PublicationsPath = "/api/v1/console/publications/";

    protected string PublicationId { get; private set; } = string.Empty;

    protected abstract string Kind { get; }

    public override async Task<JsonNode> ReadAsync()
    {
        var publication = await Server.GetAsync(PublicationsPath + PublicationId);
        var version = await Server.GetAsync($"{PublicationsPath}{PublicationId}/versions/{publication["activeVersionId"]}");
        return new JsonObject { ["publication"] = publication, ["activeVersion"] = version };
    }

    protected override async Task SeedAsync()
    {
        var layer = await SeededLayer.CreateAsync(Server);
        var body = JsonNode.Parse("""
            {"title":"City map","sourceContentId":"content-1","sourcePackageId":"package-1","contentPayload":"{\"sections\":[]}","contentVersionId":"content-v4",
             "sourceMetadataRevision":12,"sourceMetadataEtag":"metadata-12","appManifestId":"manifest-1","appBundleArtifactId":"bundle-1",
             "defaultViewBbox":{"crs":"EPSG:3857","minX":-17620000.25,"minY":2140000.5,"maxX":-17500000,"maxY":2470000.75},
             "policy":{"visibility":"organization","embeddable":true},
             "provenance":[{"kind":"process","refId":"run-9","rel":"generatedBy"}],"jobId":"job-1","operationId":"operation-1"}
            """)!;
        body["kind"] = Kind;
        body["routeSlug"] = $"round-trip-{Guid.NewGuid():N}";
        body["dependencies"] = new JsonArray(new JsonObject
        {
            ["kind"] = "layer", ["refId"] = layer.ResourceId, ["revision"] = 5, ["etag"] = "layer-5", ["label"] = "Assets"
        });
        var created = await Server.SendAsync(HttpMethod.Post, PublicationsPath, body);
        PublicationId = (string)created["publicationId"]!;
    }

    protected IRenderedComponent<IComponent> RenderAt<TPage>(LiveConsole console, string route)
        where TPage : class, IComponent
    {
        console.Services.GetRequiredService<NavigationManager>().NavigateTo($"{route}?publicationId={PublicationId}");
        return console.Render<TPage>();
    }
}

internal sealed class PublicationRepublishEditor : PublicationEditor
{
    public override string Name => "Publishing page: republish";

    public override IReadOnlyList<PageWrite> Covers => Writes<OperatePublishingPage>("IPublishingWorkspaceDataSource.RepublishAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.activeVersion.title", "$.publication.activeTitle"];

    protected override string Kind => "map";

    protected override string SaveButton => "input[aria-label='Republish title'] + button";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("input[aria-label='Republish title']").Input("City map 2027");

    protected override void PressSave(IRenderedComponent<IComponent> page)
    {
        base.PressSave(page);
        AcceptConfirmation(page);
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        RenderAt<OperatePublishingPage>(console, "/operate/publishing");
}

internal sealed class ReportAccessEditor : PublicationEditor
{
    public override string Name => "Report: who can see it";

    public override IReadOnlyList<PageWrite> Covers => Writes<StudioReportBuilderPage>("IStudioReportPublicationDataSource.UpdatePolicyAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.publication.policy.embeddable"];

    protected override string Kind => "report";

    protected override string SaveButton => ".studio-report-breakpoint ~ .console-button-secondary:nth-last-of-type(2)";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-report-content-issue] input[type='checkbox']").Change(false);

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        RenderAt<StudioReportBuilderPage>(console, "/studio/report");
}
