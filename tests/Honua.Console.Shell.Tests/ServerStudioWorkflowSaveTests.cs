using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ServerStudioWorkflowPackageClientTests
{
    private const string SingleJobConflict = "The server refuses to publish this workflow in the chosen mode, because it has steps that use another step's result and failure edges and steps with retries or other run settings. Choose Scheduled job without an invocation endpoint, and set a cron schedule.";

    private const string ChangedSinceRead = "The stored workflow has changed since this page last read or saved it, so nothing was saved.";

    private const string RetriedSteps = """
        {"nodes":[
          {"nodeId":"a","nodeTypeId":"process:test.echo","retryPolicy":{"maxAttempts":3,"initialDelaySeconds":2,"backoffMultiplier":2.5,"maxDelaySeconds":30}},
          {"nodeId":"b","nodeTypeId":"process:test.echo","retryPolicy":{"maxAttempts":3,"initialDelaySeconds":2,"backoffMultiplier":2.5,"maxDelaySeconds":30}}]}
        """;

    [Theory]
    [InlineData("{}", "")]
    [InlineData("""{"publicationIntent":{"routeSlug":"parcel-nightly-normalizer"}}""", "parcel-nightly-normalizer")]
    public async Task SavingAWorkflow_KeepsItsAddressAndInventsNone(string storedSettings, string expectedAddress)
    {
        var editorMetadata = new Dictionary<string, string> { [ServerStudioWorkflowPackageClient.AuthoringStateKey] = storedSettings };
        var api = StoredWorkflow(JsonSerializer.Serialize(new WorkflowGraph { EditorMetadata = editorMetadata }));
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;

        await client.SaveVersionAsync(draft, "unchanged");

        using var saved = JsonDocument.Parse(api.Packages[0].Graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]);
        Assert.Equal(expectedAddress, saved.RootElement.GetProperty("publicationIntent").GetProperty("routeSlug").GetString());
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("parcel-nightly-normalizer", "parcel-nightly-normalizer")]
    public async Task PublishingAProcessEndpoint_SendsAnAddressOnlyWhenThereIsOne(string address, string? expectedProcessId)
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        Assert.Empty(draft.PublicationIntent.RouteSlug);
        draft.PublicationIntent.Mode = StudioWorkflowContractValues.PublicationModeProcessEndpoint;
        draft.PublicationIntent.RouteSlug = address;

        var published = await client.PublishAsync(draft);

        var publication = Assert.Single(api.Publications);
        Assert.Equal(expectedProcessId, publication.ProcessId);
        Assert.Equal(publication.EndpointPath, published.InvocationEndpoint);
    }

    [Fact]
    public async Task ChangedAttempts_KeepTheOtherRetrySettingsOfEveryStep()
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;

        draft.RetryPolicy.MaxAttempts = 1;
        draft.ApplyRetryToAllNodes();
        Assert.All(draft.Nodes, node => Assert.Null(node.RetryPolicy));
        draft.RetryPolicy.MaxAttempts = 5;
        draft.ApplyRetryToAllNodes();
        await client.SaveVersionAsync(draft, "more attempts");

        var expected = new StepRetryPolicy { MaxAttempts = 5, InitialDelaySeconds = 2, BackoffMultiplier = 2.5, MaxDelaySeconds = 30 };
        Assert.Equal([expected, expected], api.Packages[0].Graph.Nodes.Select(node => node.RetryPolicy));
    }

    [Fact]
    public async Task SaveVersion_WorkflowSavedElsewhereMeanwhile_IsRefusedAndKeepsTheStoredWorkflow()
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        draft.Title = "Edited here";
        var elsewhere = api.Packages[0] with { Name = "Saved by a colleague", UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(1) };
        api.Packages[0] = elsewhere;

        var result = await client.SaveVersionAsync(draft, "late save");

        Assert.Equal(
            new StudioWorkflowSaveConflict("Saved by a colleague", elsewhere.UpdatedAt, ChangedSinceRead),
            result.Conflict);
        Assert.Equal(ChangedSinceRead, Assert.Single(result.ValidationIssues).Message);
        Assert.Equal((string.Empty, null), (result.VersionId, result.BindingState));
        Assert.Same(elsewhere, Assert.Single(api.Packages));
        Assert.Empty(api.Versions);
    }

    [Fact]
    public Task SaveVersion_AfterASaveWithoutAnAnswer_SavesTheNextEdits() => AssertNextEditsAreSavedAfterAsync(NoAnswer);

    [Fact]
    public Task SaveVersion_AfterASaveWhoseAnswerBrokeOff_SavesTheNextEdits() =>
        AssertNextEditsAreSavedAfterAsync(() => Answer("The response was interrupted.", 200));

    private static async Task AssertNextEditsAreSavedAfterAsync(Func<WorkflowEndpointResult<WorkflowPackage>> lostAnswer)
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        draft.Title = " First edit ";
        draft.Summary = " ";
        api.NextSaveAnswer = lostAnswer;

        var lost = await client.SaveVersionAsync(draft, "answer lost");
        Assert.NotNull(lost.BindingState);
        Assert.Equal("First edit", api.Packages[0].Name);
        draft.Title = "Second edit";
        var next = await client.SaveVersionAsync(draft, "more edits");

        Assert.Equal((null, null, 1), (next.Conflict, next.BindingState, next.VersionNumber));
        Assert.Equal("Second edit", api.Packages[0].Name);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("step")]
    [InlineData("metadata")]
    public async Task SaveVersion_ChangedElsewhereAfterALostAnswer_IsRefused(string changed)
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        api.NextSaveAnswer = NoAnswer;
        await client.SaveVersionAsync(draft, "answer lost");
        var stored = api.Packages[0];
        var elsewhere = changed switch
        {
            "name" => stored with { Name = "Changed elsewhere" },
            "step" => stored with { Graph = stored.Graph with { Nodes = [stored.Graph.Nodes[0] with { TimeoutSeconds = 9 }, stored.Graph.Nodes[1]] } },
            _ => stored with { Metadata = new Dictionary<string, string> { ["owner"] = "colleague" } }
        };
        api.Packages[0] = elsewhere;

        var result = await client.SaveVersionAsync(draft, "late save");

        Assert.Equal(new StudioWorkflowSaveConflict(elsewhere.Name, elsewhere.UpdatedAt, ChangedSinceRead), result.Conflict);
        Assert.Same(elsewhere, Assert.Single(api.Packages));
    }

    [Theory]
    [InlineData(3, 60, 30)]
    [InlineData(2, 90, 90)]
    [InlineData(2, 20, 30)]
    public void ChangedRetries_RaiseTheLongestDelayOnlyForALongerBackoff(int attempts, int backoff, int expectedLongest)
    {
        var stored = new StepRetryPolicy { MaxAttempts = 2, InitialDelaySeconds = 60, MaxDelaySeconds = 30 };

        var changed = new StudioWorkflowRetryPolicy { MaxAttempts = attempts, BackoffSeconds = backoff }.ApplyTo(stored);

        Assert.Equal(stored with { MaxAttempts = attempts, InitialDelaySeconds = backoff, MaxDelaySeconds = expectedLongest }, changed);
    }

    [Fact]
    public async Task OldDraftWithOneAttemptForTheWorkflow_OpensWithoutRetrySettings()
    {
        var api = StoredWorkflow("""{"nodes":[{"nodeId":"a","nodeTypeId":"process:test.echo"}],"editorMetadata":{"console.editorState":"{\"retryPolicy\":{\"maxAttempts\":1,\"backoffSeconds\":0}}"}}""");

        var draft = (await new ServerStudioWorkflowPackageClient(api).GetDraftAsync("stored"))!;

        Assert.Null(Assert.Single(draft.Nodes).RetryPolicy);
    }

    [Fact]
    public async Task SaveVersion_SeveralSavesInOneSession_AreAccepted()
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;

        await client.SaveVersionAsync(draft, "first");
        draft.Title = "Second title";
        var second = await client.SaveVersionAsync(draft, "second");

        Assert.Empty(second.ValidationIssues);
        Assert.Equal(("Second title", 2), (api.Packages[0].Name, second.VersionNumber));
    }

    [Fact]
    public async Task SaveVersion_WhenTheStoredWorkflowCannotBeRead_SavesNothing()
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        api.Packages.Clear();

        var result = await client.SaveVersionAsync(draft, "gone");

        Assert.NotNull(result.BindingState);
        Assert.Empty(api.Packages);
    }

    [Fact]
    public async Task SaveVersion_WorkerSettings_AreNeitherAddedNorLost()
    {
        const string stored = """{"workerProfile":{"profileId":"memory-optimized","runtime":"r","cpu":99,"memoryGb":1,"maxParallelism":900,"queue":"night"},"parameters":[{"name":"county","type":"string","required":true,"defaultValue":"maui","description":"d","unit":"u"}]}""";
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        await client.SaveVersionAsync((await client.GetDraftAsync("stored"))!, "no edits");
        Assert.Null(api.Packages[0].Graph.WorkerProfile);
        using (var untouched = JsonDocument.Parse(api.Packages[0].Graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]))
        {
            Assert.False(untouched.RootElement.TryGetProperty("workerProfile", out _));
            Assert.False(untouched.RootElement.TryGetProperty("parameters", out _));
        }

        api.Packages[0] = api.Packages[0] with
        {
            Graph = api.Packages[0].Graph with
            {
                WorkerProfile = "memory-optimized",
                EditorMetadata = new Dictionary<string, string> { [ServerStudioWorkflowPackageClient.AuthoringStateKey] = stored }
            }
        };

        await client.SaveVersionAsync((await client.GetDraftAsync("stored"))!, "no edits");

        var graph = api.Packages[0].Graph;
        Assert.Equal("memory-optimized", graph.WorkerProfile);
        using var before = JsonDocument.Parse(stored);
        using var after = JsonDocument.Parse(graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]);
        foreach (var property in before.RootElement.EnumerateObject())
        {
            Assert.True(JsonElement.DeepEquals(property.Value, after.RootElement.GetProperty(property.Name)), after.RootElement.GetRawText());
        }
    }

    [Theory]
    [InlineData("batch-workflow")]
    [InlineData("process-endpoint")]
    public void ModeConflict_NamesWhatASingleJobCannotRun(string mode)
    {
        var draft = DraftThatNeedsSeveralJobs();
        draft.PublicationIntent.Mode = mode;

        Assert.Equal(SingleJobConflict, ServerStudioWorkflowPackageClient.FindModeConflict(draft));
    }

    [Fact]
    public void ModeConflict_ScheduledJobWithAnEndpoint_IsASingleJob()
    {
        var draft = DraftThatNeedsSeveralJobs();
        draft.PublicationIntent.Mode = StudioWorkflowContractValues.PublicationModeScheduledJob;
        Assert.Null(ServerStudioWorkflowPackageClient.FindModeConflict(draft));

        draft.PublicationIntent.ExposeInvocationEndpoint = true;

        Assert.Equal(SingleJobConflict, ServerStudioWorkflowPackageClient.FindModeConflict(draft));
    }

    [Fact]
    public void ModeConflict_StepsThatPassNoResult_CanBeASingleJob()
    {
        var draft = LinkedDraft();
        draft.Edges[0].InputTypedByHand = true;

        Assert.Null(ServerStudioWorkflowPackageClient.FindModeConflict(draft));
    }

    [Fact]
    public async Task SaveVersion_StoredElsewhereAfterARefusedSave_IsAConflict()
    {
        var api = StoredWorkflow(RetriedSteps);
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("stored"))!;
        draft.Title = "Refused here";
        api.NextSaveAnswer = () => Answer("The request is not valid.", 400);
        await client.SaveVersionAsync(draft, "refused");
        var sameElsewhere = api.Packages[0];

        var result = await client.SaveVersionAsync(draft, "again");

        Assert.Equal(new StudioWorkflowSaveConflict("Refused here", sameElsewhere.UpdatedAt, ChangedSinceRead), result.Conflict);
        Assert.Same(sameElsewhere, Assert.Single(api.Packages));
    }

    private static WorkflowEndpointResult<WorkflowPackage> NoAnswer() => Answer("The server did not answer.", null);

    private static WorkflowEndpointResult<WorkflowPackage> Answer(string detail, int? status) =>
        WorkflowEndpointResult<WorkflowPackage>.FromIssue(new WorkflowEndpointIssue("Unavailable", "PUT", detail, status));

    private static StudioWorkflowPackageDraft DraftThatNeedsSeveralJobs()
    {
        var draft = LinkedDraft();
        draft.Nodes[0].TimeoutSeconds = 5;
        draft.Edges.Add(new StudioWorkflowEdge { FromNodeId = "a", ToNodeId = "b", Kind = StudioWorkflowContractValues.EdgeKindFailure });
        return draft;
    }

    private static StudioWorkflowPackageDraft LinkedDraft() => new()
    {
        Nodes =
        [
            new StudioWorkflowNode { Id = "a", OutputPorts = ["FeatureLayer"] },
            new StudioWorkflowNode { Id = "b", InputPorts = ["layerId"] }
        ],
        Edges = [new StudioWorkflowEdge { FromNodeId = "a", ToNodeId = "b", FromPort = "FeatureLayer", ToPort = "layerId" }]
    };

    private static FakeWorkflowApi StoredWorkflow(string graph)
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "stored",
            Name = "Stored",
            Graph = JsonSerializer.Deserialize<WorkflowGraph>(graph)!,
            UpdatedAt = DateTimeOffset.UnixEpoch
        });
        return api;
    }
}
