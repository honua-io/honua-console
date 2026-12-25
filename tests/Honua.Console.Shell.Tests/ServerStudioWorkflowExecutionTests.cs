using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ServerStudioWorkflowPackageClientTests
{
    [Fact]
    public async Task SaveVersion_RetrySettings_AreExecutableNodeFields()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.RetryPolicy.MaxAttempts = 3;
        draft.RetryPolicy.BackoffSeconds = 7;
        draft.ApplyRetryToAllNodes();
        await client.SaveVersionAsync(draft, "execution");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(Assert.Single(api.Packages).Graph));
        Assert.Equal(2, json.RootElement.GetProperty("nodes").GetArrayLength());
        foreach (var node in json.RootElement.GetProperty("nodes").EnumerateArray())
        {
            Assert.Equal(3, node.GetProperty("retryPolicy").GetProperty("maxAttempts").GetInt32());
            Assert.Equal(7, node.GetProperty("retryPolicy").GetProperty("initialDelaySeconds").GetInt32());
            Assert.Equal("Fail", node.GetProperty("failurePolicy").GetString());
        }
        Assert.False(json.RootElement.GetProperty("editorMetadata").TryGetProperty(ServerStudioWorkflowPackageClient.EditorStateKey, out _));
        var state = json.RootElement.GetProperty("editorMetadata").GetProperty(ServerStudioWorkflowPackageClient.AuthoringStateKey).GetString();
        Assert.DoesNotContain("retryPolicy", state!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveVersion_FailureEdges_AreControlOnly()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.Edges.Add(new StudioWorkflowEdge
        {
            FromNodeId = draft.Nodes[0].Id,
            ToNodeId = draft.Nodes[1].Id,
            Kind = StudioWorkflowContractValues.EdgeKindFailure
        });
        await client.SaveVersionAsync(draft, "failure edge");
        var edge = Assert.Single(Assert.Single(api.Packages).Graph.Edges);
        Assert.Equal(WorkflowEdgeKind.Failure, edge.Kind);
        Assert.Null(edge.TargetPort);
        Assert.Null(edge.SourcePort);
        var reloaded = (await client.GetDraftAsync(draft.ContentItemId))!;
        Assert.Equal(StudioWorkflowContractValues.EdgeKindFailure, Assert.Single(reloaded.Edges).Kind);
    }

    [Fact]
    public async Task SaveVersion_TypedExecutionSettings_RoundTripThenApplyChangedDefaults()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "imported",
            Name = "Imported",
            Graph = JsonSerializer.Deserialize<WorkflowGraph>("""
                {"nodes":[{"nodeId":"source","nodeTypeId":"process:test.echo",
                "retryPolicy":{"maxAttempts":3,"initialDelaySeconds":2,"backoffMultiplier":2,"maxDelaySeconds":30}},
                {"nodeId":"work","nodeTypeId":"process:test.echo","failurePolicy":"Skip","timeoutSeconds":9,
                "condition":{"sourceStepId":"source","kind":"HasArtifact","artifactLabel":"roads","threshold":2,"negate":true},
                "forEach":{"items":["east","west"],"maxIterations":2}}]}
                """)!
        });
        var draft = (await client.GetDraftAsync("imported"))!;
        var before = StudioWorkflowPackageDraftContent.CreateFingerprint(draft);
        draft.Nodes[1].TimeoutSeconds = 10;
        Assert.NotEqual(before, StudioWorkflowPackageDraftContent.CreateFingerprint(draft));
        await client.SaveVersionAsync(draft, "typed settings");
        var saved = Assert.Single(api.Packages).Graph.Nodes;
        Assert.Equal(2.0, saved[0].RetryPolicy!.BackoffMultiplier);
        Assert.Equal(30, saved[0].RetryPolicy!.MaxDelaySeconds);
        Assert.Equal(WorkflowStepFailurePolicy.Skip, saved[1].FailurePolicy);
        Assert.Equal(10, saved[1].TimeoutSeconds);
        Assert.Equal("source", saved[1].Condition!.SourceStepId);
        Assert.Equal(WorkflowStepConditionKind.HasArtifact, saved[1].Condition!.Kind);
        Assert.Equal(2, saved[1].Condition!.Threshold);
        Assert.Equal("roads", saved[1].Condition!.ArtifactLabel);
        Assert.True(saved[1].Condition!.Negate);
        Assert.Equal(new[] { "east", "west" }, saved[1].ForEach!.Items);
        Assert.Equal("${item}", saved[1].ForEach!.ItemPlaceholder);
        Assert.Equal(2, saved[1].ForEach!.MaxIterations);

        var reloaded = (await client.GetDraftAsync("imported"))!;
        reloaded.RetryPolicy.MaxAttempts = 5;
        reloaded.ApplyRetryToAllNodes();
        await client.SaveVersionAsync(reloaded, "updated defaults");
        Assert.All(Assert.Single(api.Packages).Graph.Nodes, node => Assert.Equal(5, node.RetryPolicy!.MaxAttempts));
        reloaded.Nodes[0].RetryPolicy = new StepRetryPolicy { MaxAttempts = 8, InitialDelaySeconds = 3 };
        await client.SaveVersionAsync(reloaded, "same defaults, changed node");
        Assert.Equal(8, api.Packages[0].Graph.Nodes[0].RetryPolicy!.MaxAttempts);
        Assert.Equal(10, api.Packages[0].Graph.Nodes[1].TimeoutSeconds);
        Assert.Equal(WorkflowStepFailurePolicy.Skip, api.Packages[0].Graph.Nodes[1].FailurePolicy);
    }

    [Fact]
    public async Task SaveVersion_LegacyRetryMetadata_MigratesToExecutableFields()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "legacy",
            Name = "Legacy",
            Graph = new WorkflowGraph
            {
                Nodes = [new WorkflowNode { NodeId = "work", NodeTypeId = "process:test.echo" }],
                EditorMetadata = new Dictionary<string, string>
                {
                    [ServerStudioWorkflowPackageClient.EditorStateKey] = """{"retryPolicy":{"maxAttempts":7,"backoffSeconds":8,"failureMode":"route-failure-edges"},"parameters":[{"name":"county","type":"string","required":true}],"publicationIntent":{"mode":"scheduled-job","routeSlug":"nightly"}}"""
                }
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("legacy"))!;
        await client.SaveVersionAsync(draft, "migrate retry settings");
        Assert.Equal(7, Assert.Single(api.Packages).Graph.Nodes[0].RetryPolicy!.MaxAttempts);
        Assert.Equal(8, api.Packages[0].Graph.Nodes[0].RetryPolicy!.InitialDelaySeconds);
        Assert.False(api.Packages[0].Graph.EditorMetadata.ContainsKey(ServerStudioWorkflowPackageClient.EditorStateKey));
        Assert.True(api.Packages[0].Graph.EditorMetadata.ContainsKey(ServerStudioWorkflowPackageClient.AuthoringStateKey));
        var reloaded = (await client.GetDraftAsync("legacy"))!;
        using var parameters = JsonDocument.Parse("""[{"name":"county","type":"string","required":true}]""");
        Assert.True(JsonElement.DeepEquals(parameters.RootElement, reloaded.UnknownAuthoringState!["parameters"]));
        Assert.Equal("scheduled-job", reloaded.PublicationIntent.Mode);
        Assert.Equal("nightly", reloaded.PublicationIntent.RouteSlug);
    }

    [Theory]
    [InlineData("quarantine-artifacts")]
    [InlineData("unknown-policy")]
    [InlineData("fail-fast")]
    public async Task SaveAndPublish_UnsupportedFailureMode_ShowsValidationWithoutCallingServer(string mode)
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.RetryPolicy.FailureMode = mode;
        draft.Edges.Add(new StudioWorkflowEdge { Kind = StudioWorkflowContractValues.EdgeKindFailure });
        var saved = await client.SaveVersionAsync(draft, "unsupported");
        Assert.Contains(saved.ValidationIssues, issue => issue.Scope == "retryPolicy.failureMode");
        var published = await client.PublishAsync(draft);
        Assert.Equal("blocked", published.Status);
        Assert.Null(published.BindingState);
        Assert.Contains(published.ValidationIssues, issue => issue.Scope == "retryPolicy.failureMode");
        Assert.Empty(api.Packages);
        Assert.Empty(api.Publications);
        var dryRun = await client.DryRunAsync(draft);
        Assert.Equal("blocked", dryRun.Status);
        Assert.Null(dryRun.BindingState);
        Assert.Contains(dryRun.ValidationIssues, issue => issue.Scope == "retryPolicy.failureMode");
        Assert.Empty(api.Packages);
    }

    [Fact]
    public async Task SaveVersion_StoredPaletteMarkers_AreNotSentAsProcessParameters()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "palette-draft",
            Name = "Palette draft",
            Graph = new WorkflowGraph
            {
                Nodes =
                [
                    StepWith("marked", ("source", "console-palette"), ("status", "draft"), ("distance", "10")),
                    StepWith("authored", ("source", "parcels"), ("status", "draft"))
                ]
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("palette-draft"))!;
        draft.Nodes[0].Configuration["source"] = "https://data.example.org/dem.tif";

        await client.SaveVersionAsync(draft, "palette step");

        var nodes = Assert.Single(api.Packages).Graph.Nodes;
        Assert.Equal(["distance", "source"], nodes[0].Parameters.Keys.Order());
        Assert.Equal(["source", "status"], nodes[1].Parameters.Keys.Order());

        static WorkflowNode StepWith(string id, params (string Name, string Value)[] parameters) => new()
        {
            NodeId = id,
            NodeTypeId = "process:test.echo",
            Parameters = parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.Value)
        };
    }

    private static WorkflowPackage PackageWithValuesTheEditorDoesNotShow() => new()
    {
        PackageId = "authored-by-api",
        Name = "Authored by API",
        Namespace = "county.assessor",
        Metadata = new Dictionary<string, string> { ["costCenter"] = "gis-42" },
        Graph = new WorkflowGraph
        {
            SchemaVersion = "workflow-package.v2",
            EditorMetadata = new Dictionary<string, string>
            {
                ["otherEditor.zoom"] = "3",
                [ServerStudioWorkflowPackageClient.AuthoringStateKey] = """{"reviewNote":"check with parcels","parameters":[{"name":"region","unit":"county"}]}"""
            },
            Nodes =
            [
                new WorkflowNode
                {
                    NodeId = "a",
                    NodeTypeId = "process:test.echo",
                    WorkerProfile = "high-memory",
                    Metadata = new Dictionary<string, string> { ["owner"] = "parcels-team" }
                }
            ]
        }
    };

    [Fact]
    public async Task SaveVersion_ValuesTheEditorDoesNotShow_AreKept()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(PackageWithValuesTheEditorDoesNotShow());
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("authored-by-api"))!;
        draft.Nodes[0].Label = "Echo parcels";

        await client.SaveVersionAsync(draft, "rename step");

        var saved = Assert.Single(api.Packages);
        Assert.Equal("county.assessor", saved.Namespace);
        Assert.Equal("gis-42", Assert.Single(saved.Metadata).Value);
        Assert.Equal("workflow-package.v2", saved.Graph.SchemaVersion);
        Assert.Equal("3", saved.Graph.EditorMetadata["otherEditor.zoom"]);
        using var authoringState = JsonDocument.Parse(saved.Graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]);
        Assert.Equal("check with parcels", authoringState.RootElement.GetProperty("reviewNote").GetString());
        Assert.Equal("county", authoringState.RootElement.GetProperty("parameters")[0].GetProperty("unit").GetString());
        var node = Assert.Single(saved.Graph.Nodes);
        Assert.Equal("high-memory", node.WorkerProfile);
        Assert.Equal("parcels-team", node.Metadata["owner"]);
        Assert.Equal("Echo parcels", node.Metadata[ServerStudioWorkflowPackageClient.NodeLabelKey]);
    }

    [Fact]
    public async Task SaveVersion_UneditedGraph_KeepsStoredEdgesAndDisabledSchedule()
    {
        var edges = new WorkflowEdge[]
        {
            new() { SourceNodeId = "a", TargetNodeId = "b", TargetPort = "features" },
            new() { SourceNodeId = "b", TargetNodeId = "c", Kind = WorkflowEdgeKind.Control },
            new() { SourceNodeId = "a", TargetNodeId = "c", SourcePort = "0", TargetPort = "mask" }
        };
        var schedule = new WorkflowSchedule { CronExpression = "0 3 * * *", TimeZone = "UTC", Enabled = false };
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "authored-by-api",
            Name = "Authored by API",
            Graph = new WorkflowGraph
            {
                Nodes = [.. new[] { "a", "b", "c" }.Select(id => new WorkflowNode { NodeId = id, NodeTypeId = "process:test.echo" })],
                Edges = edges,
                Schedule = schedule
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);

        await client.SaveVersionAsync((await client.GetDraftAsync("authored-by-api"))!, "no edits");

        var saved = Assert.Single(api.Packages).Graph;
        Assert.Equal(edges, saved.Edges);
        Assert.Equal(schedule, saved.Schedule);
    }

    [Fact]
    public async Task SaveVersion_NewEdgeBetweenUnnamedPorts_NamesNoPort()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.Edges.Add(new StudioWorkflowEdge { FromNodeId = draft.Nodes[0].Id, ToNodeId = draft.Nodes[1].Id });

        await client.SaveVersionAsync(draft, "new edge");

        var edge = Assert.Single(Assert.Single(api.Packages).Graph.Edges);
        Assert.Null(edge.SourcePort);
        Assert.Null(edge.TargetPort);
    }

    [Fact]
    public async Task SaveVersion_NewEdgeBetweenDeclaredPorts_SelectsTheResultByPosition()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.Nodes[0].OutputPorts = ["FeatureLayer", "Table"];
        draft.Nodes[1].InputPorts = ["features"];
        draft.Edges.Add(new StudioWorkflowEdge { FromNodeId = draft.Nodes[0].Id, ToNodeId = draft.Nodes[1].Id, FromPort = "Table", ToPort = "features" });

        await client.SaveVersionAsync(draft, "new edge");

        var edge = Assert.Single(Assert.Single(api.Packages).Graph.Edges);
        Assert.Equal("1", edge.SourcePort);
        Assert.Equal("features", edge.TargetPort);
    }

    [Fact]
    public async Task SaveVersion_InputTypedByHand_IsNotOverwrittenByAnEarlierStep()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "wired",
            Name = "Wired",
            Graph = new WorkflowGraph
            {
                Nodes = [.. new[] { "a", "b" }.Select(id => new WorkflowNode { NodeId = id, NodeTypeId = "process:test.echo" })],
                Edges = [new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", TargetPort = "layerId" }]
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("wired"))!;
        draft.Nodes[1].Configuration["layerId"] = "12";
        var wiredFingerprint = StudioWorkflowPackageDraftContent.CreateFingerprint(draft);
        draft.Edges[0].InputTypedByHand = true;
        Assert.NotEqual(wiredFingerprint, StudioWorkflowPackageDraftContent.CreateFingerprint(draft));

        await client.SaveVersionAsync(draft, "typed input");

        var graph = Assert.Single(api.Packages).Graph;
        Assert.Null(Assert.Single(graph.Edges).TargetPort);
        Assert.Equal("12", graph.Nodes[1].Parameters["layerId"]);

        var reopened = (await client.GetDraftAsync("wired"))!;
        var reopenedEdge = Assert.Single(reopened.Edges);
        Assert.True(reopenedEdge.InputTypedByHand);
        reopened.Nodes[1].Configuration.Remove("layerId");
        reopenedEdge.InputTypedByHand = false;
        await client.SaveVersionAsync(reopened, "wire again");
        Assert.Equal("layerId", Assert.Single(Assert.Single(api.Packages).Graph.Edges).TargetPort);
    }

    [Fact]
    public async Task ReopenedDraft_TwoConnectionsBetweenTheSameSteps_RestoresTheReplacedOne()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "wired-twice",
            Name = "Wired twice",
            Graph = new WorkflowGraph
            {
                Nodes = [.. new[] { "a", "b" }.Select(id => new WorkflowNode { NodeId = id, NodeTypeId = "process:test.echo" })],
                Edges =
                [
                    new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b" },
                    new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", TargetPort = "layerId" }
                ]
            }
        });
        var stored = api.Packages[0].Graph.Edges;
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("wired-twice"))!;
        draft.Nodes[1].Configuration["layerId"] = "12";
        draft.Edges[1].InputTypedByHand = true;
        await client.SaveVersionAsync(draft, "typed input");

        var reopened = (await client.GetDraftAsync("wired-twice"))!;

        Assert.Equal([false, true], reopened.Edges.Select(edge => edge.InputTypedByHand));
        reopened.Nodes[1].Configuration.Remove("layerId");
        reopened.Edges[1].InputTypedByHand = false;
        await client.SaveVersionAsync(reopened, "wire again");
        Assert.Equal(stored, Assert.Single(api.Packages).Graph.Edges);
    }

    [Fact]
    public async Task ReopenedDraft_WithoutASavedOutput_GuessesNothingAndKeepsTheRecord()
    {
        const string olderRecord = """{"replacedWires":[{"fromNodeId":"a","toNodeId":"b","input":"layerId","note":"typed"}]}""";
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "older-draft",
            Name = "Older draft",
            Graph = new WorkflowGraph
            {
                Nodes =
                [
                    new WorkflowNode { NodeId = "a", NodeTypeId = "process:test.echo" },
                    new WorkflowNode { NodeId = "b", NodeTypeId = "process:test.echo", Parameters = new Dictionary<string, string> { ["layerId"] = "12" } }
                ],
                Edges = [.. new[] { "0", "1" }.Select(port => new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", SourcePort = port })],
                EditorMetadata = new Dictionary<string, string> { [ServerStudioWorkflowPackageClient.AuthoringStateKey] = olderRecord }
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("older-draft"))!;
        Assert.DoesNotContain(draft.Edges, edge => edge.InputTypedByHand);

        await client.SaveVersionAsync(draft, "no edits");

        using var state = JsonDocument.Parse(api.Packages[0].Graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]);
        var record = Assert.Single(state.RootElement.GetProperty("replacedWires").EnumerateArray());
        Assert.Equal("layerId", record.GetProperty("input").GetString());
        Assert.Equal("typed", record.GetProperty("note").GetString());
    }

    [Fact]
    public async Task SaveVersion_RestoredConnection_KeepsUnknownPropertiesOfItsRecord()
    {
        const string storedRecord = """{"replacedWires":[{"fromNodeId":"a","toNodeId":"b","input":"layerId","position":0,"note":"typed"}]}""";
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "typed-input",
            Name = "Typed input",
            Graph = new WorkflowGraph
            {
                Nodes =
                [
                    new WorkflowNode { NodeId = "a", NodeTypeId = "process:test.echo" },
                    new WorkflowNode { NodeId = "b", NodeTypeId = "process:test.echo", Parameters = new Dictionary<string, string> { ["layerId"] = "12" } }
                ],
                Edges = [new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b" }],
                EditorMetadata = new Dictionary<string, string> { [ServerStudioWorkflowPackageClient.AuthoringStateKey] = storedRecord }
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("typed-input"))!;
        Assert.True(Assert.Single(draft.Edges).InputTypedByHand);

        await client.SaveVersionAsync(draft, "no edits");

        using var state = JsonDocument.Parse(api.Packages[0].Graph.EditorMetadata[ServerStudioWorkflowPackageClient.AuthoringStateKey]);
        var record = Assert.Single(state.RootElement.GetProperty("replacedWires").EnumerateArray());
        Assert.Equal("typed", record.GetProperty("note").GetString());
    }

    [Fact]
    public async Task ReopenedDraft_ConnectionsReorderedByAnotherTool_RestoresTheOneWithTheSavedOutput()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "two-outputs",
            Name = "Two outputs",
            Graph = new WorkflowGraph
            {
                Nodes = [.. new[] { "a", "b" }.Select(id => new WorkflowNode { NodeId = id, NodeTypeId = "process:test.echo" })],
                Edges =
                [
                    new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", SourcePort = "0", TargetPort = "layerId" },
                    new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", SourcePort = "1" }
                ]
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("two-outputs"))!;
        draft.Nodes[1].Configuration["layerId"] = "12";
        draft.Edges[0].InputTypedByHand = true;
        await client.SaveVersionAsync(draft, "typed input");
        var saved = api.Packages[0];
        api.Packages[0] = saved with { Graph = saved.Graph with { Edges = [.. saved.Graph.Edges.Reverse()] } };

        var reopened = (await client.GetDraftAsync("two-outputs"))!;

        var restored = Assert.Single(reopened.Edges, edge => edge.InputTypedByHand);
        Assert.Equal("0", restored.FromPort);
    }

    [Theory]
    [InlineData("out", null)]
    [InlineData("features", "0")]
    public async Task SaveVersion_StoredEditorPortNames_AreRepaired(string storedSource, string? repairedSource)
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "saved-earlier",
            Name = "Saved earlier",
            Graph = new WorkflowGraph
            {
                Nodes =
                [
                    new WorkflowNode { NodeId = "a", NodeTypeId = "honua.source.feature-layer" },
                    new WorkflowNode { NodeId = "b", NodeTypeId = "honua.transform.filter" }
                ],
                Edges = [new WorkflowEdge { SourceNodeId = "a", TargetNodeId = "b", SourcePort = storedSource, TargetPort = "in" }]
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);

        await client.SaveVersionAsync((await client.GetDraftAsync("saved-earlier"))!, "no edits");

        var edge = Assert.Single(Assert.Single(api.Packages).Graph.Edges);
        Assert.Equal(repairedSource, edge.SourcePort);
        Assert.Null(edge.TargetPort);
    }

    [Fact]
    public async Task Publish_DisabledSchedule_StaysDisabledAndStartsNoRun()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.PublicationIntent.Mode = StudioWorkflowContractValues.PublicationModeScheduledJob;
        draft.Schedule = new StudioWorkflowSchedule { Mode = "cron", Cron = "0 3 * * *", Enabled = false };

        var published = await client.PublishAsync(draft);

        Assert.Equal("disabled", published.Status);
        Assert.Equal(0, api.RunCount);
        Assert.False(Assert.Single(api.Publications).Schedule!.Enabled);
        Assert.Contains(published.ValidationIssues, issue => issue.Scope == "schedule" && issue.Severity == "warning");
    }

    [Fact]
    public async Task SaveAndPublish_EventSchedule_IsRefusedInsteadOfSavingACronSchedule()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.Schedule = new StudioWorkflowSchedule { Mode = "event" };

        var saved = await client.SaveVersionAsync(draft, "event schedule");
        var published = await client.PublishAsync(draft);

        Assert.Contains(saved.ValidationIssues, issue => issue.Scope == "schedule.mode");
        Assert.Equal("blocked", published.Status);
        Assert.Empty(api.Packages);
        Assert.Empty(api.Publications);
    }

    [Fact]
    public async Task SaveVersion_FailFastWithoutFailureEdges_PreservesAuthoringChoiceOnReload()
    {
        var api = new FakeWorkflowApi();
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        draft.RetryPolicy.FailureMode = "fail-fast";
        var saved = await client.SaveVersionAsync(draft, "fail-fast");
        Assert.Empty(saved.ValidationIssues);
        var reloaded = (await client.GetDraftAsync(draft.ContentItemId))!;
        Assert.Equal("fail-fast", reloaded.RetryPolicy.FailureMode);
    }

    [Fact]
    public async Task SaveVersion_MixedRetryPolicies_PreservesAbsentPolicy()
    {
        var api = new FakeWorkflowApi();
        api.Packages.Add(new WorkflowPackage
        {
            PackageId = "mixed",
            Name = "Mixed",
            Graph = new WorkflowGraph
            {
                Nodes = [new WorkflowNode { NodeId = "source", NodeTypeId = "process:test.echo", RetryPolicy = new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 2 } },
                    new WorkflowNode { NodeId = "sink", NodeTypeId = "process:test.echo" }]
            }
        });
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = (await client.GetDraftAsync("mixed"))!;
        await client.SaveVersionAsync(draft, "no retry edit");
        Assert.Null(Assert.Single(api.Packages).Graph.Nodes[1].RetryPolicy);
    }

    [Fact]
    public async Task Publish_ServerRejectsNewExecutionFields_ShowsValidationOnBoundSurface()
    {
        var api = new FakeWorkflowApi { VersionStatusCode = 400 };
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        var result = await client.PublishAsync(draft);
        Assert.Equal("blocked", result.Status);
        Assert.Null(result.BindingState);
        Assert.Contains(result.ValidationIssues, issue => issue.Scope == "graph");
    }

    [Fact]
    public async Task DryRun_ServerRejectsExecutionFields_ReturnsValidationWithoutBindingFailure()
    {
        var api = new FakeWorkflowApi { VersionStatusCode = 400 };
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        var result = await client.DryRunAsync(draft);
        Assert.Equal("blocked", result.Status);
        Assert.Null(result.BindingState);
        Assert.Contains(result.ValidationIssues, issue => issue.Scope == "graph");
        Assert.NotEmpty(result.Logs);
    }

    [Fact]
    public async Task DryRun_CreatedVersionCarriesFailures_RepeatedCallsUseSameServerValidation()
    {
        var api = new FakeWorkflowApi
        {
            VersionValidation = new WorkflowPackageValidationResult
            {
                IsValid = false,
                Failures = [new WorkflowPackageValidationFailure { Code = "INVALID_TIMEOUT", FieldPath = "graph.nodes[work].timeoutSeconds", Message = "Timeout must be positive." }]
            }
        };
        var client = new ServerStudioWorkflowPackageClient(api);
        var draft = await NewDraftWithSinkAsync(client);
        var first = await client.DryRunAsync(draft);
        var second = await client.DryRunAsync(draft);
        Assert.Equal(2, api.DryRunCalls);
        Assert.Equal("blocked", first.Status);
        Assert.Equal(first.Status, second.Status);
        Assert.Null(first.BindingState);
        Assert.Null(second.BindingState);
        Assert.Contains(first.Logs, log => log.Contains("Timeout must be positive.", StringComparison.Ordinal));
        Assert.Equal(first.Logs, second.Logs);
        Assert.Equal("graph.nodes[work].timeoutSeconds", Assert.Single(first.ValidationIssues).Scope);
        Assert.Equal(first.ValidationIssues[0].Message, Assert.Single(second.ValidationIssues).Message);
    }

}
