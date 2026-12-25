using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

// Steps that share their retry settings before an edit share them after it, whatever the order of the edits.
public sealed partial class StudioWorkflowEditorPageTests
{
    private const string ThreeAttempts = """{"nodes":[{"nodeId":"a","nodeTypeId":"process:test.echo","timeoutSeconds":9,"retryPolicy":{"maxAttempts":3,"initialDelaySeconds":60,"backoffMultiplier":2.5,"maxDelaySeconds":60}},{"nodeId":"b","nodeTypeId":"process:test.echo","retryPolicy":{"maxAttempts":3,"initialDelaySeconds":60,"backoffMultiplier":2.5,"maxDelaySeconds":60}}]}""";
    private const string OneAttempt = """{"nodes":[{"nodeId":"a","nodeTypeId":"process:test.echo","retryPolicy":{"maxAttempts":1,"initialDelaySeconds":5,"backoffMultiplier":2,"maxDelaySeconds":300}}]}""";
    private const string OneAttemptAndNone = """{"nodes":[{"nodeId":"a","nodeTypeId":"process:test.echo","retryPolicy":{"maxAttempts":1,"initialDelaySeconds":5,"backoffMultiplier":2,"maxDelaySeconds":300}},{"nodeId":"b","nodeTypeId":"process:test.echo"}]}""";

    [Fact]
    public Task CaseA_StepAddedBeforeAShorterBackoff_HasTheRetriesOfTheOtherSteps() => AssertSharedRetriesAsync(
        TwoSteps,
        ["attempts 3", "backoff 60", "add", "backoff 30"],
        new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 30, BackoffMultiplier = 1, MaxDelaySeconds = 30 });

    [Fact]
    public Task CaseB_StepAddedAfterARaisedLongestDelay_HasTheRetriesOfTheOtherSteps() => AssertSharedRetriesAsync(
        ThreeAttempts,
        ["backoff 120", "add", "backoff 90"],
        new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 90, BackoffMultiplier = 2.5, MaxDelaySeconds = 90 });

    [Fact]
    public Task CaseC_AttemptsSetAfterRemovingRetrySettings_AreTheSameForEveryStep() => AssertSharedRetriesAsync(
        OneAttemptAndNone,
        ["remove", "attempts 3"],
        new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 0, BackoffMultiplier = 1, MaxDelaySeconds = 1 });

    [Fact]
    public async Task EditsInAnyOrder_KeepSharedRetriesShared()
    {
        for (var seed = 1; seed <= 24; seed++)
        {
            var random = new Random(seed);
            var stored = new[] { TwoSteps, ThreeAttempts, OneAttempt }[seed % 3];
            using var editor = await RetryEditor.OpenAsync(stored);
            for (var step = 0; step < 20; step++)
            {
                var edit = NextEdit(random);
                await editor.DoAsync(edit);
                editor.AssertShared($"seed {seed}, step {step}, {edit}");
            }

            await editor.DoAsync("reload");
            editor.AssertStoredWorkflow($"seed {seed}");
        }
    }

    private static string NextEdit(Random random) => random.Next(8) switch
    {
        0 or 1 => $"attempts {random.Next(1, 6)}",
        2 or 3 => $"backoff {new[] { 0, 5, 30, 60, 90, 120, 400 }[random.Next(7)]}",
        4 => "add",
        5 => "delete",
        6 => "remove",
        _ => random.Next(2) == 0 ? "save" : "reload"
    };

    private static async Task AssertSharedRetriesAsync(string stored, string[] edits, StepRetryPolicy expected)
    {
        using var editor = await RetryEditor.OpenAsync(stored);
        foreach (var edit in edits)
        {
            await editor.DoAsync(edit);
        }

        Assert.All(editor.Policies, policy => Assert.Equal(expected, policy));
        Assert.True(editor.CanEditRetries);
        await editor.DoAsync("reload");
        editor.AssertStoredWorkflow("after a save");
        Assert.All(editor.Policies, policy => Assert.Equal(expected, policy));
        Assert.True(editor.CanEditRetries);
    }

    private static string Json(object? value) => JsonSerializer.Serialize(value);

    // The editor page over a stored workflow, with the workflow and the retry settings it is expected to have.
    private sealed class RetryEditor : IDisposable
    {
        private readonly WorkflowStoreServer _server;
        private readonly List<WorkflowNode> _steps = [];
        private BunitContext _context = null!;
        private IRenderedComponent<StudioWorkflowEditorPage> _page = null!;
        private StudioWorkflowPackageDraft _draft = null!;
        private WorkflowPackage _expected = null!;
        private StepRetryPolicy? _shared;
        private StepRetryPolicy? _opened;
        private int _attempts;
        private int _backoff;

        private RetryEditor(string stored) => _server = new WorkflowStoreServer(stored);

        public IEnumerable<StepRetryPolicy?> Policies => _draft.Nodes.Select(node => node.RetryPolicy);

        public bool CanEditRetries => RetryInputs().Length == 2;

        // A save without edits first, because it adds the labels and positions that the page gives to stored steps.
        public static async Task<RetryEditor> OpenAsync(string stored)
        {
            var editor = new RetryEditor(stored);
            var client = editor._server.Client();
            await client.SaveVersionAsync((await client.GetDraftAsync(WorkflowStoreServer.PackageId))!, string.Empty);
            editor._expected = editor._server.Package;
            editor._steps.AddRange(editor._expected.Graph.Nodes);
            await editor.OpenPageAsync();
            return editor;
        }

        public async Task DoAsync(string edit)
        {
            var parts = edit.Split(' ');
            switch (parts[0])
            {
                case "attempts":
                    SetRetries(attempts: int.Parse(parts[1]), _backoff);
                    RetryInputs()[0].Change(_attempts);
                    break;
                case "backoff" when _attempts > 1:
                    SetRetries(_attempts, backoff: int.Parse(parts[1]));
                    RetryInputs()[1].Change(_backoff);
                    break;
                case "add":
                    Add();
                    break;
                case "delete" when _steps.Count > 1:
                    _steps.RemoveAt(_steps.Count - 1);
                    _draft.Nodes.RemoveAt(_draft.Nodes.Count - 1);
                    break;
                case "remove" when _page.FindAll("[data-workflow-unused-retries]").Count > 0:
                    FindButton(_page, "Remove retry settings").Click();
                    (_attempts, _backoff, _opened, _shared) = (1, 0, null, null);
                    break;
                case "save" or "reload":
                    await FindButton(_page, "Save draft").ClickAsync(new());
                    AssertStoredWorkflow(edit);
                    break;
            }

            if (edit == "reload")
            {
                await OpenPageAsync();
            }
        }

        public void AssertShared(string when)
        {
            Assert.True(
                Policies.All(policy => policy == _shared),
                $"{when}: expected {_draft.Nodes.Count} times {_shared?.ToString() ?? "none"}, but got {string.Join("; ", Policies.Select(policy => policy?.ToString() ?? "none"))}");
            Assert.True(CanEditRetries, when);
        }

        public void AssertStoredWorkflow(string when)
        {
            var expected = _expected with
            {
                Graph = _expected.Graph with { Nodes = _steps.Select(step => step with { RetryPolicy = _shared }).ToArray() },
                LatestVersion = _server.Package.LatestVersion,
                UpdatedAt = _server.Package.UpdatedAt
            };
            Assert.True(Json(expected) == Json(_server.Package), $"{when}: expected {Json(expected)}, but got {Json(_server.Package)}");
        }

        public void Dispose() => _context.Dispose();

        private void SetRetries(int attempts, int backoff)
        {
            (_attempts, _backoff) = (attempts, backoff);
            _shared = Expected(attempts, backoff);
        }

        // The page shows attempts and backoff. The multiplier stays as opened, and so does the longest delay unless a
        // changed backoff is longer.
        private StepRetryPolicy? Expected(int attempts, int backoff)
        {
            if (attempts == 1)
            {
                return null;
            }

            var longest = _opened?.MaxDelaySeconds ?? 1;
            return new StepRetryPolicy
            {
                MaxAttempts = attempts,
                InitialDelaySeconds = backoff,
                BackoffMultiplier = _opened?.BackoffMultiplier ?? 1,
                MaxDelaySeconds = backoff > longest ? backoff : longest
            };
        }

        private void Add()
        {
            _page.Find(".workflow-palette-item").Click();
            _steps.Add(new WorkflowNode
            {
                NodeId = _draft.Nodes[^1].Id,
                NodeTypeId = "process:test.echo",
                Metadata = new Dictionary<string, string>
                {
                    ["console.label"] = "Echo",
                    ["console.column"] = $"{_steps.Count + 1}",
                    ["console.row"] = "1"
                }
            });
        }

        private async Task OpenPageAsync()
        {
            _context?.Dispose();
            var server = _server.Client();
            var opened = await server.OpenEditorAsync(WorkflowStoreServer.PackageId);
            _draft = opened.Draft!;
            _context = EditorContext(new RecordingWorkflowPackageClient
            {
                PendingLoad = Task.FromResult(opened),
                SaveHandler = draft => server.SaveVersionAsync(draft, string.Empty)
            });
            _page = _context.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "earlier"));
            var policies = _server.Package.Graph.Nodes.Select(node => node.RetryPolicy).Distinct().ToArray();
            _opened = _shared = policies.Length == 1 ? policies[0] : null;
            (_attempts, _backoff) = (_opened?.MaxAttempts ?? 1, _opened?.InitialDelaySeconds ?? 0);
        }

        private IElement[] RetryInputs() => _page.FindAll("[aria-label='Retry and failure behavior'] input").ToArray();
    }
}
