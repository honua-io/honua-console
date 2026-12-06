using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;
using OpsAutonomySettingsResponse = Honua.Sdk.Admin.Models.OpsAutonomySettingsResponse;

namespace Honua.Console.Shell.Tests;

public sealed partial class OperateCopilotPageTests
{
    [Fact]
    public void NeverChangedSafetySettingsReadInPlainLanguage()
    {
        using var ctx = new BunitContext();
        var snapshot = BuildAutonomySnapshot();
        snapshot = snapshot with
        {
            Settings = new OpsAutonomySettingsResponse { KillSwitchEnabled = false },
            Policies = [.. snapshot.Policies.Select(policy => policy with { UpdatedAt = null, UpdatedBy = null, IsPersisted = false })]
        };
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new StubOpsFindingsClient
        {
            List = OperateSectionResult<OpsFindingsListResponse>.Allowed(BuildAutonomyFindings())
        });
        ctx.Services.AddSingleton<IConsoleOpsAutonomyClient>(new StubOpsAutonomyClient
        {
            LoadResult = OperateSectionResult<OpsAutonomySnapshot>.Allowed(snapshot)
        });
        ctx.Services.AddSingleton<IConsoleProposalsClient>(NoProposals());

        var text = ctx.Render<OperateCopilotPage>().Find("section").TextContent;

        Assert.Contains("Safety settings have not been changed since install.", text, StringComparison.Ordinal);
        Assert.Contains("Automatic fixes", text, StringComparison.Ordinal);
        foreach (var jargon in new[] { "not reported by not reported", "Would-have-been-safe streak", "projection", "server contract", "Server-confirmed", "route time", "blast-radius" })
        {
            Assert.DoesNotContain(jargon, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void InformationalFindingsSitUnderCollapsedRecentNotices()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new StubOpsFindingsClient
        {
            List = OperateSectionResult<OpsFindingsListResponse>.Allowed(BuildList())
        });
        ctx.Services.AddSingleton<IConsoleOpsAutonomyClient>(UnsupportedAutonomy());
        ctx.Services.AddSingleton<IConsoleProposalsClient>(NoProposals());

        var page = ctx.Render<OperateCopilotPage>();

        Assert.NotNull(page.Find("[data-open-findings] [data-finding-id='platform-release-skew-abc123']"));
        var notices = page.Find("details[data-recent-notices]");
        Assert.False(notices.HasAttribute("open"));
        Assert.NotNull(notices.QuerySelector("[data-finding-id='gp-queue-idle-def456']"));
        Assert.Null(page.Find("[data-finding-id='platform-release-skew-abc123'] [data-finding-details]").GetAttribute("open"));
    }
}
