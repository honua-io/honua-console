using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal abstract class PublicationEditor : StoredDocumentEditor
{
    protected const string PublicationsPath = "/api/v1/console/publications/";

    protected string PublicationId { get; private set; } = string.Empty;

    protected abstract string Kind { get; }

    protected virtual string ContentPayload => """{"sections":[]}""";

    protected static IReadOnlyList<AllowedDifference> WrittenForEveryChange { get; } =
        Stamps("The server writes this for every change of a publication.", "$.route.etag", "$.route.updatedAt");

    protected static IReadOnlyList<AllowedDifference> WrittenForEveryVersion { get; } =
    [
        .. WrittenForEveryChange,
        .. Stamps(
            "A republish adds a version, and the server identifies it.",
            "$.route.activeVersionId", "$.activeVersion.versionId", "$.activeVersion.createdAt",
            "$.activeVersion.correlationId", "$.activeVersion.auditRef")
    ];

    protected static void ExpectANewVersion(JsonNode document)
    {
        var (route, version) = (document["route"]!, document["activeVersion"]!);
        route["previousVersionId"] = (string)route["activeVersionId"]!;
        route["activeRevision"] = (int)route["activeRevision"]! + 1;
        version["revision"] = (int)version["revision"]! + 1;
    }

    protected override void ExpectEverySave(JsonNode document) =>
        document["route"]!["generation"] = (int)document["route"]!["generation"]! + 1;

    protected override IReadOnlyList<string> IdsInTheSavePath => [PublicationId];

    public override async Task<JsonNode> ReadAsync()
    {
        var route = (await Server.GetAsync(PublicationsPath + PublicationId))["route"]!.DeepClone();
        var version = await Server.GetAsync($"{PublicationsPath}{PublicationId}/versions/{route["activeVersionId"]}");
        return new JsonObject { ["route"] = route, ["activeVersion"] = version };
    }

    protected override async Task SeedAsync()
    {
        var layer = await SeededLayer.CreateAsync(Server);
        var body = JsonNode.Parse("""
            {"title":"City map","sourceContentId":"content-1","sourcePackageId":"package-1","contentVersionId":"content-v4",
             "sourceMetadataRevision":12,"sourceMetadataEtag":"metadata-12","appManifestId":"manifest-1","appBundleArtifactId":"bundle-1",
             "defaultViewBbox":{"crs":"EPSG:3857","minX":-17620000.25,"minY":2140000.5,"maxX":-17500000,"maxY":2470000.75},
             "policy":{"visibility":"organization","embed":{"allowEmbedding":true,"allowedOrigins":["https://maps.example.org"],"frameAncestors":["https://maps.example.org"]},
                       "share":{"allowSharing":true,"allowAnonymous":false,"allowedScopes":["roads"]},
                       "service":{"requireAuthenticatedServices":true,"allowedServiceIds":["city"]}},
             "provenance":[{"kind":"process","refId":"run-9","rel":"generatedBy"}],"jobId":"job-1","operationId":"operation-1"}
            """)!;
        body["contentPayload"] = ContentPayload;
        body["kind"] = Kind;
        body["routeSlug"] = $"round-trip-{Guid.NewGuid():N}";
        body["dependencies"] = new JsonArray(new JsonObject
        {
            ["kind"] = "layer",
            ["refId"] = layer.PublicationId,
            ["revision"] = 5,
            ["etag"] = "layer-5",
            ["label"] = "Assets"
        });
        var created = await Server.SendAsync(HttpMethod.Post, PublicationsPath, body);
        PublicationId = (string)created["route"]!["publicationId"]!;
    }

    protected static IReadOnlyList<AllowedDifference> Stamps(string reason, params string[] paths) =>
        [.. paths.Select(path => new AllowedDifference(path, reason))];

    protected IRenderedComponent<IComponent> OpenReport(LiveConsole console)
    {
        var page = RenderAt<StudioReportBuilderPage>(console, "/studio/report");
        page.Use("[data-report-publication]", report =>
            report.QuerySelectorAll("button").Single(button => button.TextContent == "Edit / republish").Click());
        return page;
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

    protected override void ExpectTheChange(JsonNode document) =>
        document["activeVersion"]!["title"] = "City map 2027";

    public override IReadOnlyList<AllowedDifference> AllowedDifferences => WrittenForEveryVersion;

    protected override void ExpectEverySave(JsonNode document)
    {
        base.ExpectEverySave(document);
        ExpectANewVersion(document);
    }

    protected override string Kind => "map";

    protected override string SaveButton => "input[aria-label='Republish title'] + button";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("input[aria-label='Republish title']", control => control.Input("City map 2027"));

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

    protected override void ExpectTheChange(JsonNode document) =>
        document["route"]!["policy"]!["embed"]!["allowEmbedding"] = false;

    public override IReadOnlyList<AllowedDifference> AllowedDifferences => WrittenForEveryChange;

    protected override string Kind => "report";

    protected override string SaveButton => ".studio-report-breakpoint ~ .console-button-secondary:nth-last-of-type(2)";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-report-content-issue] input[type='checkbox']", control => control.Change(false));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        OpenReport(console);
}

// Renamed elsewhere before the editor opens it, so the title and the document's title differ.
internal sealed class ReportContentEditor : PublicationEditor
{
    private const string TitleGivenElsewhere = "Renamed elsewhere";

    public override string Name => "Report: content, renamed elsewhere first";

    public override IReadOnlyList<PageWrite> Covers => Writes<StudioReportBuilderPage>("IStudioReportPublicationDataSource.PublishAsync");

    protected override void ExpectTheChange(JsonNode document) =>
        document["content"]!["narrative"] = "Assets of this month";

    public override IReadOnlyList<AllowedDifference> AllowedDifferences =>
    [
        .. WrittenForEveryVersion,
        new("$.activeVersion.contentHash", "The server computes it from the content.")
    ];

    // The document takes the title the report was given elsewhere. The ids belong to the document that it replaces.
    protected override void ExpectEverySave(JsonNode document)
    {
        base.ExpectEverySave(document);
        ExpectANewVersion(document);
        document["content"]!["title"] = TitleGivenElsewhere;
        foreach (var id in new[] { "contentVersionId", "jobId", "operationId" })
        {
            document["activeVersion"]!.AsObject().Remove(id);
        }
    }

    protected override string Kind => "report";

    protected override string ContentPayload => """
        {"format":"honua.report-document.v1","title":"City map","description":"Monthly","narrative":"All assets","theme":"plain",
         "bindings":[{"alias":"assets","contentRef":"content:assets","versionPin":"4","note":"kept"}],
         "panels":[{"title":"By kind","kind":"chart","bindingAlias":"assets","note":"kept","chartSpec":{"$schema":"https://vega.github.io/schema/vega-lite/v5.json","mark":"bar","encoding":{"x":{"field":"category","type":"nominal"}}}},
                   {"title":"Where","kind":"map","bindingAlias":"assets"}]}
        """;

    protected override string SaveButton => ".studio-report-bar .console-button:not(.console-button-secondary)";

    public override async Task<JsonNode> ReadAsync()
    {
        var stored = await base.ReadAsync();
        var version = stored["activeVersion"]!["versionId"];
        var (status, answer) = await Server.TrySendAsync(HttpMethod.Get, $"{PublicationsPath}{PublicationId}/versions/{version}/document");
        Assert.True(status == 200, $"The server did not return the content of the published report: HTTP {status}.");
        stored["content"] = JsonNode.Parse((string)answer!["contentPayload"]!);
        return stored;
    }

    protected override async Task SeedAsync()
    {
        await base.SeedAsync();
        var version = (await base.ReadAsync())["activeVersion"]!.DeepClone();
        version["title"] = TitleGivenElsewhere;
        await Server.SendAsync(HttpMethod.Post, $"{PublicationsPath}{PublicationId}/republish", version);
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("textarea[placeholder^='Context shown above']", control => control.Change("Assets of this month"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        OpenReport(console);
}
