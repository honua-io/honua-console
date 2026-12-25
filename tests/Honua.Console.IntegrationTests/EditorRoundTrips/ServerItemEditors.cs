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

    protected override void ExpectTheChange(JsonNode document) =>
        document["description"] = "Moved to the new database";

    protected override IReadOnlyList<string> IdsInTheSavePath => [_path.Split('/')[^1]];

    protected override string SaveButton => "[data-connection-edit-save]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync(_path);

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-edit-description]", control => control.Change("Moved to the new database"));

    protected override async Task SeedAsync()
    {
        var created = await Server.SendAsync(HttpMethod.Post, "/api/v1/admin/connections/", new JsonObject
        {
            ["name"] = $"by_secret_{Guid.NewGuid():N}",
            ["description"] = "City database",
            ["provider"] = "postgis",
            ["secretReference"] = $"env:{EditorRoundTripFixture.DatabaseSecret}",
            ["secretType"] = "env",
            ["sslRequired"] = true,
            ["sslMode"] = "Require"
        });
        _path = $"/api/v1/admin/connections/{created["connectionId"]}";
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console)
    {
        var page = console.Render<OperateConnectionDetailPage>(parameters => parameters.Add(component => component.ConnectionId, _path.Split('/')[^1]));
        page.Press("[data-connection-edit-toggle]");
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

    protected override void ExpectTheChange(JsonNode document) =>
        RemoveEntry(document["allowedReferrers"]!, "https://b.example");

    protected override IReadOnlyList<string> IdsInTheSavePath => [_id];

    protected override string SaveButton => "[data-edit-restrictions-save]";

    public override async Task<JsonNode> ReadAsync() =>
        (await Server.GetAsync(KeysPath)).AsArray().Single(key => (string?)key!["id"] == _id)!.DeepClone();

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Press("[data-apikey-restrictions-modal] button[aria-label*='https://b.example']");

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
        page.Press($"[data-apikey-restrictions='{_id}']");
        return page;
    }
}

internal class AlertRuleEditor : StoredDocumentEditor
{
    private const string RulesPath = "/api/v1/admin/alerts/rules";
    private string _id = string.Empty;

    public override string Name => "Alert rule on a value";

    public override IReadOnlyList<PageWrite> Covers => Writes<OperateAlertRuleDetailPage>("IOperateAlertRulesDataSource.SaveRuleAsync");

    protected override void ExpectTheChange(JsonNode document) =>
        document["ruleName"] = "Tall buildings";

    protected virtual string Trigger => "threshold";

    protected virtual string Conditions => """{"field":"height","operator":">","value":12.5,"note":"kept"}""";

    protected override IReadOnlyList<string> IdsInTheSavePath => [_id];

    protected override string SaveButton => "[data-rule-save]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync($"{RulesPath}/{_id}");

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-rule-name]", control => control.Change("Tall buildings"));

    protected override async Task SeedAsync()
    {
        var layer = await SeededLayer.CreateAsync(Server);
        var zone = await Server.SendAsync(HttpMethod.Post, "/api/v1/admin/alerts/zones", new JsonObject
        {
            ["serviceId"] = layer.ServiceName,
            ["zoneName"] = "Harbour",
            ["wkt"] = "POLYGON((0 0, 0 1, 1 1, 1 0, 0 0))",
            ["srid"] = 4326
        });
        var created = await Server.SendAsync(HttpMethod.Post, RulesPath, new JsonObject
        {
            ["serviceId"] = layer.ServiceName,
            ["layerId"] = layer.LayerId,
            ["ruleName"] = "High buildings",
            ["triggerType"] = Trigger,
            ["zoneId"] = Trigger == "threshold" ? null : zone["zoneId"]!.DeepClone(),
            ["conditionsJson"] = Conditions,
            ["cooldownSeconds"] = 90,
            ["severity"] = "critical",
            ["editionRequired"] = "pro",
            ["channels"] = new JsonArray("email", "aws_sns"),
            ["isActive"] = true
        });
        _id = created["ruleId"]!.ToString();
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateAlertRuleDetailPage>(page => page.Add(component => component.RuleId, _id));
}

internal sealed class DwellRuleEditor : AlertRuleEditor
{
    public override string Name => "Alert rule on time spent in a zone";

    protected override string Trigger => "dwell";

    protected override string Conditions => """{"dwellSeconds":90,"note":"kept"}""";
}
