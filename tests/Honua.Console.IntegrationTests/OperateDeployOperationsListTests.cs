using Bunit;
using Microsoft.AspNetCore.Components;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateDeployOperationsListTests
{
    [Fact]
    public void RendersRowsFromRealListClient_AndShowsManualPill_WhenRealtimeNotRegistered()
    {
        var client = new InMemoryConsoleDeployOperationsClient([Awaiting("op-1"), Awaiting("op-2")]);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);

        var list = ctx.Render<OperateDeployOperationsList>();

        list.WaitForAssertion(
            () =>
            {
                Assert.Equal(2, list.FindAll(".operate-deploy-proposal-row").Count);
                Assert.Equal("Manual", list.Find("[data-realtime-pill]").TextContent.Trim());
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Unsupported_RendersHonestUnsupportedSurface_ForOlderServer()
    {
        // Simulate an older server: the list route itself is unsupported.
        var unsupportedClient = new UnsupportedListClient();

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(unsupportedClient);

        var list = ctx.Render<OperateDeployOperationsList>();

        list.WaitForAssertion(
            () => Assert.Contains("not available on the connected server", list.Markup, StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void SelectingRow_RaisesOnSelect()
    {
        DeployOperationProposal? selected = null;
        var client = new InMemoryConsoleDeployOperationsClient([Awaiting("op-selectable")]);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);

        var list = ctx.Render<OperateDeployOperationsList>(p => p
            .Add(x => x.OnSelect, EventCallback.Factory.Create<DeployOperationProposal>(this, p2 => selected = p2)));

        list.WaitForAssertion(
            () => Assert.NotNull(list.Find("button.operate-deploy-proposal-select")),
            TimeSpan.FromSeconds(5));

        list.Find("button.operate-deploy-proposal-select").Click();

        Assert.NotNull(selected);
        Assert.Equal("op-selectable", selected!.OperationId);
    }

    [Theory]
    [InlineData("[data-filter-status]", "Failed")]
    [InlineData("[data-filter-kind]", "Rollback")]
    public void ChangingAFilterOnALaterPage_ShowsTheFirstPageOfMatches(string filter, string value)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(new InMemoryConsoleDeployOperationsClient(ThirtyOperationsAndOneFailedRollback()));
        var list = ctx.Render<OperateDeployOperationsList>();
        list.Find("[data-page-next]").Click();
        Assert.Contains("Page 2", list.Find(".operate-deploy-operations-paging").TextContent, StringComparison.Ordinal);

        list.Find(filter).Change(value);

        Assert.Single(list.FindAll(".operate-deploy-proposal-row"));
        Assert.Contains("Page 1", list.Find(".operate-deploy-operations-paging").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangingAFilterWhileALaterPageLoads_ShowsTheFirstPageOfMatches()
    {
        using var ctx = new BunitContext();
        var operations = new InMemoryConsoleDeployOperationsClient(ThirtyOperationsAndOneFailedRollback());
        var client = new ResetListClient { Operations = operations };
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);
        var list = ctx.Render<OperateDeployOperationsList>();
        var secondPage = new TaskCompletionSource<OperateSectionResult<DeployOperationListView>>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Pending = secondPage.Task;
        list.Find("[data-page-next]").Click();

        list.Find("[data-filter-status]").Change("Failed");
        client.Pending = null;
        secondPage.SetResult(await operations.ListAsync(new(Page: 2, PageSize: 25)));

        list.WaitForAssertion(() => Assert.Single(list.FindAll(".operate-deploy-proposal-row")));
    }

    [Theory]
    [InlineData("", 0, "No deploy operation: The server returned no deploy operation.")]
    [InlineData("Failed", 0, "No matching operation: The server returned no operation for the selected status and kind.")]
    [InlineData("", 1, "No operation on this page: The server returned no operation for this page of the list.")]
    public void EmptyList_SaysWhatWasRead(string status, int total, string expected)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(new ResetListClient
        {
            Pending = Task.FromResult(OperateSectionResult<DeployOperationListView>.Allowed(new([], 1, 25, total, false))),
        });
        var list = ctx.Render<OperateDeployOperationsList>();

        list.Find("[data-filter-status]").Change(status);

        var panel = list.FindComponent<OperateSectionStatusPanel>().Instance;
        Assert.Equal(expected, $"{panel.EmptyTitle}: {panel.EmptyMessage}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayReset_AwaitsListReconciliation_AndRejectsUnavailableRead(bool unavailable)
    {
        using var ctx = new BunitContext();
        var client = new ResetListClient();
        var realtime = new ResetRealtimeClient();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);
        ctx.Services.AddSingleton<IConsoleDeployOperationRealtimeClient>(realtime);
        var cut = ctx.Render<OperateDeployOperationsList>();
        var pending = new TaskCompletionSource<OperateSectionResult<DeployOperationListView>>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Pending = pending.Task;
        var reset = cut.InvokeAsync(realtime.ResetAsync);
        cut.WaitForAssertion(() => Assert.Equal(2, client.Reads));
        Assert.False(reset.IsCompleted);
        pending.SetResult(unavailable
            ? OperateSectionResult<DeployOperationListView>.Denied(OperateSectionStatus.Unavailable, "Unavailable")
            : await new InMemoryConsoleDeployOperationsClient([Awaiting("reconciled")]).ListAsync(new()));
        if (unavailable)
            await Assert.ThrowsAsync<InvalidOperationException>(() => reset);
        else
        {
            await reset;
            Assert.Contains("reconciled", cut.Markup, StringComparison.Ordinal);
        }
        await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        await realtime.ResetAsync();
        Assert.Equal(2, client.Reads);
    }

    [Fact]
    public async Task ListThatCannotBeReadAgain_KeepsItsRows_ButAnotherListDoesNot()
    {
        using var ctx = new BunitContext();
        var client = new ResetListClient { Operations = new([Awaiting("op-1")]) };
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);
        var list = ctx.Render<OperateDeployOperationsList>();
        client.Pending = Task.FromResult(OperateSectionResult<DeployOperationListView>.Denied(OperateSectionStatus.Unavailable, "not reachable"));

        await list.Find("[data-refresh-operations]").ClickAsync(new());

        Assert.Equal("op-1", list.Find(".operate-deploy-proposal-id").TextContent.Trim());
        Assert.Equal(LastReadNotice.Text, list.Find("[data-not-read-again]").TextContent.Trim());

        list.Find("[data-filter-status]").Change("Failed");

        Assert.Contains("not reachable", list.Markup, StringComparison.Ordinal);
        Assert.Empty(list.FindAll(".operate-deploy-proposal-id"));
    }

    private sealed class ResetListClient : IConsoleDeployOperationsClient
    {
        public int Reads { get; private set; }
        public Task<OperateSectionResult<DeployOperationListView>>? Pending { get; set; }
        public InMemoryConsoleDeployOperationsClient Operations { get; init; } = new([]);
        public Task<OperateSectionResult<DeployOperationListView>> ListAsync(DeployOperationListQuery query, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Pending ?? Operations.ListAsync(query, cancellationToken);
        }
        public Task<OperateSectionResult<DeployPreflightView>> GetPreflightAsync(bool includeDiagnostics = true, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<OperateSectionResult<PlatformReleaseConvergeView>> ConvergeAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class ResetRealtimeClient : IConsoleDeployOperationRealtimeClient, IConsoleRealtimeRefreshClient
    {
        public event Action<ConsoleDeployOperationRealtimeEvent>? OperationChanged { add { } remove { } }
        public event Func<Task>? RefreshRequired;
        public Task ResetAsync() => RefreshRequired?.Invoke() ?? Task.CompletedTask;
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static DeployOperationProposal[] ThirtyOperationsAndOneFailedRollback() =>
    [
        .. Enumerable.Range(1, 30).Select(index => Awaiting($"op-{index}")),
        Awaiting("op-failed") with { RawStatus = "Failed", Kind = "Rollback" }
    ];

    private static DeployOperationProposal Awaiting(string operationId) => new(
        OperationId: operationId,
        Lifecycle: DeployOperationLifecycle.AwaitingApproval,
        RawStatus: "AwaitingApproval",
        Kind: "Deploy",
        Priority: "normal",
        Service: "honua-server",
        Environment: "staging",
        DesiredRevision: "1.5.0",
        CurrentRevision: "1.4.2",
        Action: "deploy",
        ChangeSummary: "Upgrade honua-server to 1.5.0.",
        RequestedBy: "honua-devops",
        Reason: null,
        PrUrl: null,
        CommitSha: null,
        Evidence: [],
        RollbackPlan: null,
        Warnings: [],
        BlockingReasons: [],
        CreatedAt: DateTimeOffset.UtcNow.AddMinutes(-3),
        UpdatedAt: DateTimeOffset.UtcNow.AddMinutes(-1));

    private sealed class UnsupportedListClient : IConsoleDeployOperationsClient
    {
        public Task<OperateSectionResult<DeployOperationListView>> ListAsync(
            DeployOperationListQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<DeployOperationListView>.Denied(
                OperateSectionStatus.Unsupported,
                "The honua-server deploy-operations list API is not available on the connected server."));

        public Task<OperateSectionResult<DeployPreflightView>> GetPreflightAsync(
            bool includeDiagnostics = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<DeployPreflightView>.Denied(OperateSectionStatus.Unsupported, "n/a"));

        public Task<OperateSectionResult<PlatformReleaseConvergeView>> ConvergeAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<PlatformReleaseConvergeView>.Denied(OperateSectionStatus.Unsupported, "n/a"));
    }
}
