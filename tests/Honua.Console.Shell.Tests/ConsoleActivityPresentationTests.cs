using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleActivityPresentationTests
{
    private static ObservabilityAuditRecordResponse Row(string actorType, string? agent = null) => new()
    {
        Actor = "kai@example.org",
        ActorType = actorType,
        ActorAgent = agent,
        ResourceType = "operation_proposal",
        ResourceId = "p-47",
        Action = "operation.approval_denied",
        CorrelationId = "corr-1",
    };

    [Theory]
    [InlineData("UserId", "Claude Desktop", "Claude Desktop | Agent · on behalf of kai@example.org | agent")]
    [InlineData("ApiKey", "catalog-curator", "catalog-curator | Agent · API key | agent")]
    [InlineData("UserId", "kai@example.org", "kai@example.org | Agent | agent")]
    [InlineData("System", "catalog-curator", "catalog-curator | Agent | agent")]
    [InlineData("UserId", null, "kai@example.org | Person | person")]
    [InlineData("ApiKey", " ", "API key | kai@example.org | key")]
    [InlineData("System", null, "kai@example.org | System | system")]
    [InlineData("Anonymous", null, "Anonymous | Not signed in | person")]
    public void Actor_NamesThePersonAgentOrKey(string actorType, string? agent, string expected)
    {
        var actor = ConsoleActivityPresentation.Actor(Row(actorType, agent));

        Assert.Equal(expected, $"{actor.Name} | {actor.Channel} | {actor.Kind}");
    }

    [Theory]
    [InlineData(ConsoleActivityActorFilter.Any, null, "?eventType=AdminAction,ConfigChange,DataDelete&pageSize=25")]
    [InlineData(ConsoleActivityActorFilter.Agent, null, "?eventType=AdminAction,ConfigChange,DataDelete&pageSize=25&hasAgent=true")]
    [InlineData(ConsoleActivityActorFilter.Person, "a b", "?eventType=AdminAction,ConfigChange,DataDelete&pageSize=25&actorType=UserId&hasAgent=false&cursor=a%20b")]
    [InlineData(ConsoleActivityActorFilter.ApiKey, null, "?eventType=AdminAction,ConfigChange,DataDelete&pageSize=25&actorType=ApiKey&hasAgent=false")]
    [InlineData(ConsoleActivityActorFilter.System, null, "?eventType=AdminAction,ConfigChange,DataDelete&pageSize=25&actorType=System&hasAgent=false")]
    public void QueryString_AsksForChangesOnly(ConsoleActivityActorFilter actor, string? cursor, string expected) =>
        Assert.Equal(expected, ConsoleActivityPresentation.QueryString(new ConsoleActivityFeedQuery(actor, cursor)));

    [Theory]
    [InlineData(ConsoleActivityActorFilter.Person, "UserId")]
    [InlineData(ConsoleActivityActorFilter.ApiKey, "ApiKey")]
    [InlineData(ConsoleActivityActorFilter.System, "System")]
    public void Visible_KeepsOnlyTheSelectedActorKind(ConsoleActivityActorFilter filter, string actorType)
    {
        var principal = Row(actorType, " ");
        var agent = Row(actorType, "Cursor");
        ObservabilityAuditRecordResponse[] rows = [agent, principal, Row("Anonymous")];

        Assert.Same(principal, Assert.Single(ConsoleActivityPresentation.Visible(rows, filter)));
        Assert.Same(agent, Assert.Single(ConsoleActivityPresentation.Visible(rows, ConsoleActivityActorFilter.Agent)));
        Assert.Same(rows, ConsoleActivityPresentation.Visible(rows, ConsoleActivityActorFilter.Any));
    }

    [Fact]
    public void Reference_UsesRelatedEventsForOtherAuditRecords()
    {
        var config = Row("UserId") with { ResourceType = "connection", ResourceId = null };
        Assert.Equal((CorrelationIdRoutes.Resolve(CorrelationIdKind.CorrelationId, "corr-1"), "related events"), ConsoleActivityPresentation.Reference(config));
        Assert.Null(ConsoleActivityPresentation.Reference(config with { CorrelationId = " " }));
    }

    [Fact]
    public void ImportCompletedReadsAsASentence()
    {
        var import = Row("UserId") with
        {
            Actor = "oidc%7Cabc123",
            Action = "import.completed",
            ResourceType = "dataset",
            ResourceId = "honua_data.imported_parks",
            Details = """{"fileName":"parks.geojson","dataset":"honua_data.imported_parks","rowsStored":3,"rowsRejected":0,"reportId":"r-1","actorName":"Ada Admin"}""",
        };

        var actor = ConsoleActivityPresentation.Actor(import);
        Assert.Equal("Ada Admin", actor.Name);
        Assert.Equal("oidc|abc123", actor.Subject);
        Assert.Equal("Imported", ConsoleActivityPresentation.ActionText(import));
        Assert.Equal("parks.geojson into honua_data.imported_parks: 3 stored, 0 rejected", ConsoleActivityPresentation.What(import));
        Assert.Equal(("operate/data/imports/r-1", "import report"), ConsoleActivityPresentation.Reference(import));
    }

    private static ObservabilityAuditRecordResponse GenericAdminCall(string action, string route) =>
        Row("UserId") with { Action = action, ResourceType = "admin", ResourceId = route };

    [Theory]
    [InlineData("admin.post", "Changed")]
    [InlineData("admin.put", "Changed")]
    [InlineData("admin.delete", "Deleted")]
    public void GenericAdminCallsReadAsAChange(string action, string expectedAction) =>
        Assert.Equal(expectedAction, ConsoleActivityPresentation.ActionText(GenericAdminCall(action, "/api/v1/admin/")));

    [Theory]
    [InlineData("/api/v1/admin/import/upload", "Import upload")]
    [InlineData("/api/v1/admin/connections/{id}", "Connections")]
    [InlineData("/api/v1/admin/", "Server settings")]
    public void GenericAdminCallsNeverShowTheApiPath(string route, string expectedWhat)
    {
        var what = ConsoleActivityPresentation.What(GenericAdminCall("admin.post", route));

        Assert.Equal(expectedWhat, what);
        Assert.DoesNotContain("/api/", what, StringComparison.Ordinal);
    }
}
