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
            "$.route.activeVersionId", "$.activeVersion.versionId", "$.activeVersion.createdAt", "$.activeVersion.correlationId")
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
