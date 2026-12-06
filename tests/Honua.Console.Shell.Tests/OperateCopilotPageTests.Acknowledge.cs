using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed partial class OperateCopilotPageTests
{
    [Fact]
    public void AcknowledgeCallsTheServerAndRefreshesTheList()
    {
        using var ctx = new BunitContext();
        var client = new StubOpsFindingsClient
        {
            List = OperateSectionResult<OpsFindingsListResponse>.Allowed(BuildList()),
            AcknowledgeResult = OperateSectionResult<OpsFindingAcknowledgeResponse>.Allowed(new OpsFindingAcknowledgeResponse
            {
                FindingId = "platform-release-skew-abc123",
                AcknowledgedBy = "admin"
            })
        };
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(client);
        ctx.Services.AddSingleton<IConsoleOpsAutonomyClient>(UnsupportedAutonomy());
        ctx.Services.AddSingleton<IConsoleProposalsClient>(NoProposals());

        var page = ctx.Render<OperateCopilotPage>();

        Assert.Empty(page.FindAll("[data-acknowledge-finding='gp-queue-idle-def456']"));
        page.Find("[data-acknowledge-finding='platform-release-skew-abc123']").Click();

        Assert.Equal("platform-release-skew-abc123", Assert.Single(client.AcknowledgeCalls));
        Assert.Equal(2, client.ListCalls);
        Assert.Contains("Finding acknowledged", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAcknowledgedFindingShowsWhoAcknowledgedItInsteadOfTheAction()
    {
        using var ctx = new BunitContext();
        var list = BuildList();
        list.Findings![0].AcknowledgedAt = DateTimeOffset.Parse("2026-06-06T10:05:00Z", System.Globalization.CultureInfo.InvariantCulture);
        list.Findings[0].AcknowledgedBy = "admin";
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new StubOpsFindingsClient
        {
            List = OperateSectionResult<OpsFindingsListResponse>.Allowed(list)
        });
        ctx.Services.AddSingleton<IConsoleOpsAutonomyClient>(UnsupportedAutonomy());
        ctx.Services.AddSingleton<IConsoleProposalsClient>(NoProposals());

        var page = ctx.Render<OperateCopilotPage>();

        Assert.Empty(page.FindAll("[data-acknowledge-finding]"));
        Assert.Contains("Acknowledged by admin", page.Find("[data-finding-acknowledged='platform-release-skew-abc123']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AcknowledgeFailureKeepsTheListAndShowsTheServerMessage()
    {
        using var ctx = new BunitContext();
        var client = new StubOpsFindingsClient
        {
            List = OperateSectionResult<OpsFindingsListResponse>.Allowed(BuildList()),
            AcknowledgeResult = OperateSectionResult<OpsFindingAcknowledgeResponse>.Denied(
                OperateSectionStatus.Unavailable,
                "Acknowledgements need the PostgreSQL control-plane store.")
        };
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(client);
        ctx.Services.AddSingleton<IConsoleOpsAutonomyClient>(UnsupportedAutonomy());
        ctx.Services.AddSingleton<IConsoleProposalsClient>(NoProposals());

        var page = ctx.Render<OperateCopilotPage>();
        page.Find("[data-acknowledge-finding='platform-release-skew-abc123']").Click();

        Assert.Equal(1, client.ListCalls);
        Assert.Contains("control-plane store", page.Markup, StringComparison.Ordinal);
        Assert.NotNull(page.Find("[data-acknowledge-finding='platform-release-skew-abc123']"));
    }
}
