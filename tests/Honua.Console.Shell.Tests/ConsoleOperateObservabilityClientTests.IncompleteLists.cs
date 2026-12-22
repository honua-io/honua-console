using System.Net;
using System.Text;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ConsoleOperateObservabilityClientTests
{
    private const string ServerHasMore = "server has more";

    [Fact]
    public async Task AlertAndInvestigationListsSayWhenTheServerHasMore()
    {
        var client = CreateClient(RespondingWith("""{"items":[],"nextCursor":"next"}"""));

        var alerts = await client.GetAlertsAsync();
        var investigations = await client.GetInvestigationsAsync();

        Assert.Equal((OperateSectionStatus.Allowed, OperateSectionStatus.Allowed), (alerts.Status, investigations.Status));
        Assert.True(alerts.PartialResult);
        Assert.True(investigations.PartialResult);
        Assert.Contains(ServerHasMore, alerts.Message, StringComparison.Ordinal);
        Assert.Contains(ServerHasMore, investigations.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("50", alerts.Message + investigations.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompleteAlertAndInvestigationListsDoNotSayTheServerHasMore()
    {
        var client = CreateClient(RespondingWith("""{"items":[],"nextCursor":null}"""));

        var alerts = await client.GetAlertsAsync();
        var investigations = await client.GetInvestigationsAsync();

        Assert.Equal((OperateSectionStatus.Allowed, OperateSectionStatus.Allowed), (alerts.Status, investigations.Status));
        Assert.False(alerts.PartialResult);
        Assert.False(investigations.PartialResult);
        Assert.DoesNotContain(ServerHasMore, alerts.Message + investigations.Message, StringComparison.Ordinal);
    }

    private static RecordingHandler RespondingWith(string body) => new(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    });
}
