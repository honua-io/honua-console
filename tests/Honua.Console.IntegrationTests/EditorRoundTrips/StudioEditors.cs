using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed class FormEditor : StoredDocumentEditor
{
    private const string FormsPath = "/api/v1/admin/forms";
    private const string FieldSettings = "honua.formBuilder.fieldUi";
    private string _formId = string.Empty;

    public override string Name => "Form: fields, section rule and policies";

    public override IReadOnlyList<PageWrite> Covers => Writes<StudioFormBuilderPage>("IStudioFormPackageDataSource.SaveDraftAsync");

    public override IReadOnlyList<AllowedDifference> AllowedDifferences =>
    [
        new("$.etag", "The server gives every save a new revision."),
        new("$.contentHash", "The server computes it from the content.")
    ];

    // The section keeps its rule in the entry of the field that follows it.
    protected override void ExpectTheChange(JsonNode document)
    {
        document["package"]!["fields"]![1]!["visibility"]!["value"] = "Bravo";
        document["package"]!["metadata"]![FieldSettings]!["category"]!["sectionRule"]!["value"] = "Bravo";
    }

    protected override IReadOnlyList<string> IdsInTheSavePath => [_formId];

    protected override string SaveButton => "button.console-button.sfb-btn-secondary:not(.console-button-secondary)";

    protected override string RefusalMessage => "[data-validation-summary='blocking']";

    public override async Task<JsonNode> ReadAsync() => OpenFieldSettings(await Server.GetAsync($"{FormsPath}/{_formId}/versions/1"));

    // The form stores the settings of its fields as one text.
    public static JsonNode OpenFieldSettings(JsonNode form)
    {
        var metadata = form["package"]!["metadata"]!;
        metadata[FieldSettings] = JsonNode.Parse((string)metadata[FieldSettings]!);
        return form;
    }

    public static IRenderedComponent<IComponent> Open(LiveConsole console, string formId)
    {
        console.Services.GetRequiredService<NavigationManager>().NavigateTo($"/studio/form?formId={formId}");
        return console.Render<StudioFormBuilderPage>();
    }

    public static async Task<string> CreateAsync(EditorRoundTripFixture server, int layerIndex)
    {
        var layer = await SeededLayer.CreateAsync(server);
        var form = JsonNode.Parse(SeedFiles.Read("form.json"))!;
        form["target"] = new JsonObject { ["serviceId"] = layer.ServiceName, ["layerId"] = layerIndex };
        return (string)(await server.SendAsync(HttpMethod.Post, FormsPath, form))["formId"]!;
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page)
    {
        page.Press("[data-sfb-section='Building'] .sfb-section-header");
        page.Use("[data-sfb-logic-value]", control => control.Change("Bravo"));
    }

    protected override async Task SeedAsync() => _formId = await CreateAsync(Server, SeededLayer.IndexInService);

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => Open(console, _formId);
}

internal sealed class WorkflowEditor : StoredDocumentEditor
{
    private const string PackagesPath = "/api/v1/console/workflow-packages";
    private string _packageId = string.Empty;

    public override string Name => "Workflow: steps, connections and schedule";

    public override IReadOnlyList<PageWrite> Covers => Writes<StudioWorkflowEditorPage>("IStudioWorkflowPackageClient.SaveVersionAsync");

    public override IReadOnlyList<AllowedDifference> AllowedDifferences =>
        [new("$.updatedAt", "The server stamps every save.")];

    protected override void ExpectEverySave(JsonNode document) => document["latestVersion"] = 1;

    protected override void ExpectTheChange(JsonNode document) =>
        document["name"] = "Renamed workflow";

    protected override IReadOnlyList<string> IdsInTheSavePath => [_packageId];

    protected override string SaveButton => ".workflow-editor-header button:nth-of-type(2)";

    protected override string RefusalMessage => "[data-workflow-operation-issue]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync($"{PackagesPath}/{_packageId}");

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use(".workflow-title-input", control => control.Input("Renamed workflow"));

    protected override async Task SeedAsync() => _packageId = (string)
        (await Server.SendAsync(HttpMethod.Post, PackagesPath, JsonNode.Parse(SeedFiles.Read("workflow.json"))))["packageId"]!;

    // One save stores the workflow and then makes a version of it.
    protected override void PressSave(IRenderedComponent<IComponent> page)
    {
        base.PressSave(page);
        page.WaitForState(
            () => page.Find(".workflow-badge-draft").TextContent == "draft v1" || page.FindAll(RefusalMessage).Count > 0, Patience);
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<StudioWorkflowEditorPage>(parameters => parameters.Add(component => component.DraftId, _packageId));
}
