using System.Net;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using static Honua.Console.IntegrationTests.ContentPublicationRoundTrip;
using static Honua.Console.IntegrationTests.StudioFormRoundTrip;

namespace Honua.Console.IntegrationTests;

public sealed class ContentPublicationRepublishTests
{
    [Theory]
    [InlineData("map")]
    [InlineData("dashboard")]
    [InlineData("report")]
    [InlineData("app")]
    public async Task ANewTitle_ChangesOnlyTheTitle(string kind)
    {
        var live = LiveVersion(kind);

        var sent = await RepublishAsync(live, "Q4 overview");

        Assert.Equal(Normalized(ExpectedRepublish(live, "Q4 overview")), Normalized(sent));
    }

    [Fact]
    public async Task ANewTitle_KeepsMembersTheConsoleDoesNotKnow()
    {
        var live = LiveVersion("map");
        AddUnknownProperties(live, typeof(HonuaContentPublicationVersion));

        var sent = await RepublishAsync(live, "Q4 overview");

        Assert.Equal(Normalized(ExpectedRepublish(live, "Q4 overview")), Normalized(sent));
    }

    [Fact]
    public async Task NoTitle_KeepsTheLiveTitle()
    {
        var live = LiveVersion("map");

        var sent = await RepublishAsync(live, title: null);

        Assert.Equal(Normalized(ExpectedRepublish(live, LiveTitle)), Normalized(sent));
    }

    [Fact]
    public async Task AnUnreadableLiveVersion_IsNotRepublished()
    {
        var server = new ContentPublicationRoundTrip(LiveVersion("map")) { VersionStatus = HttpStatusCode.ServiceUnavailable };

        var result = await WorkspaceOf(server).RepublishAsync(PublicationId, new PublishingRepublishCommand(Title: "Q4 overview"));

        Assert.False(result.HasReview);
        Assert.Contains("nothing was republished", Assert.Single(result.CapabilityStates).Detail, StringComparison.Ordinal);
        Assert.Null(server.SentRepublish);
    }

    [Fact]
    public void TheLiveVersion_UsesEveryMemberOfTheContract()
    {
        var used = new HashSet<string>();
        var known = new HashSet<string>();
        Visit(LiveVersion("map"), typeof(HonuaContentPublicationVersion), (node, type) =>
        {
            if (type == typeof(HonuaContentPublicationPolicy))
            {
                return;
            }

            known.UnionWith(PropertiesOf(type).Select(property => $"{type.Name}.{property.Name}"));
            used.UnionWith(node.Select(property => $"{type.Name}.{property.Key}"));
        });

        Assert.Empty(known.Except(used));
    }

    [Fact]
    public async Task ARenamedReport_KeepsItsLiveTitleWhenItsContentIsEdited()
    {
        var live = LiveVersion("report");
        AddUnknownProperties(live, typeof(HonuaContentPublicationVersion));

        var (opened, sent) = await EditReportAsync(live, ReportDocument("Q3 overview"), editor => editor.Panels[0].Title = "Permits by month");

        Assert.Equal(LiveTitle, opened);
        AssertContentReplaced(live, sent, LiveTitle);
    }

    [Fact]
    public async Task AReportWhoseDocumentHasNoTitle_OpensWithItsLiveTitle()
    {
        var live = LiveVersion("report");

        var (opened, sent) = await EditReportAsync(live, ReportDocument(title: null), editor => editor.Narrative = "New text");

        Assert.Equal(LiveTitle, opened);
        AssertContentReplaced(live, sent, LiveTitle);
    }

    [Fact]
    public async Task AReportWhosePublicationHasNoTitle_OpensWithItsDocumentTitle()
    {
        var live = LiveVersion("report");
        live["title"] = null;

        var (opened, _) = await EditReportAsync(live, ReportDocument("Q3 overview"), _ => { });

        Assert.Equal("Q3 overview", opened);
    }

    [Fact]
    public async Task ATitleChangedInTheBuilder_ReachesThePublicationAndItsDocument()
    {
        var live = LiveVersion("report");

        var (_, sent) = await EditReportAsync(live, ReportDocument("Q3 overview"), editor => editor.Title = "Q4 overview");

        AssertContentReplaced(live, sent, "Q4 overview");
    }

    private static void AssertContentReplaced(JsonObject live, JsonObject sent, string title)
    {
        Assert.Equal(title, (string?)JsonNode.Parse((string)sent["contentPayload"]!)!["title"]);
        sent.Remove("contentPayload");
        Assert.Equal(
            Normalized(ExpectedRepublish(live, title, "contentHash", "contentVersionId", "jobId", "operationId")),
            Normalized(sent));
    }

    private static async Task<JsonObject> RepublishAsync(JsonObject live, string? title)
    {
        var server = new ContentPublicationRoundTrip(live);

        var result = await WorkspaceOf(server).RepublishAsync(PublicationId, new PublishingRepublishCommand(Title: title));

        Assert.Empty(result.CapabilityStates);
        return server.SentRepublish!;
    }

    private static HonuaServerPublishingWorkspaceDataSource WorkspaceOf(ContentPublicationRoundTrip server) =>
        new(server.CreateClient(), new PublishingWorkspaceOptions([]));

    private static async Task<(string OpenedTitle, JsonObject Sent)> EditReportAsync(
        JsonObject live,
        JsonObject document,
        Action<StudioReportEditorState> edit)
    {
        var server = new ContentPublicationRoundTrip(live) { Document = document };
        var source = new HonuaServerStudioReportPublicationDataSource(server.CreateClient());
        var editor = (await source.OpenForEditingAsync(PublicationId)).Editor!;
        var openedTitle = editor.Title;
        edit(editor);

        var result = await source.PublishAsync(editor);

        Assert.True(result.Succeeded, result.Message);
        return (openedTitle, server.SentRepublish!);
    }

    private static JsonObject ReportDocument(string? title)
    {
        var document = JsonNode.Parse("""
            {
              "format": "honua.report-document.v1", "description": "", "narrative": "Permits issued",
              "bindings": [ { "alias": "permits", "contentRef": "content:permits" } ],
              "panels": [ { "title": "Permits", "kind": "table", "bindingAlias": "permits" } ]
            }
            """)!.AsObject();
        if (title is not null)
        {
            document["title"] = title;
        }

        return document;
    }
}
