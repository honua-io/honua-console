using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests;

public sealed class OpsFindingCardTimestampTests
{
    [Fact]
    public void RendersDetectedAndAcknowledgedTimesInViewerLocalTimeWithSemanticTimeElement()
    {
        var hawaii = TimeZoneInfo.CreateCustomTimeZone("Pacific/Honolulu", TimeSpan.FromHours(-10), "Hawaii Standard Time", "HST");
        var detectedUtc = DateTimeOffset.Parse("2026-06-06T09:59:00Z");
        var acknowledgedUtc = DateTimeOffset.Parse("2026-06-06T10:15:30Z");
        var finding = Assert.Single(OpsFindingsMapper.Map(
            new OpsFindingsListResponse
            {
                Findings =
                [
                    new OpsFindingResponse
                    {
                        Id = "repeated-sign-in-1",
                        Rule = "repeated-sign-in-failures",
                        Severity = "Warning",
                        Title = "Repeated sign-in failures",
                        Explanation = "Sources are temporarily locked out.",
                        DetectedAt = detectedUtc,
                        AcknowledgedAt = acknowledgedUtc,
                        AcknowledgedBy = "alice@example.com"
                    }
                ]
            },
            hawaii));

        using var ctx = new BunitContext();
        var card = ctx.Render<OpsFindingCard>(parameters => parameters.Add(component => component.Finding, finding));

        var detectedTime = card.Find("[data-finding-detected='repeated-sign-in-1'] time");
        Assert.Equal("2026-06-05 23:59:00 HST", detectedTime.TextContent);
        Assert.Equal("2026-06-06T09:59:00.0000000+00:00", detectedTime.GetAttribute("datetime"));
        Assert.Equal("2026-06-06 09:59:00 UTC", detectedTime.GetAttribute("title"));

        var acknowledgedTime = card.Find("[data-finding-acknowledged='repeated-sign-in-1'] time");
        Assert.Equal("2026-06-06 00:15:30 HST", acknowledgedTime.TextContent);
        Assert.Equal("2026-06-06T10:15:30.0000000+00:00", acknowledgedTime.GetAttribute("datetime"));
        Assert.Equal("2026-06-06 10:15:30 UTC", acknowledgedTime.GetAttribute("title"));
    }

    [Fact]
    public void RendersUnknownWithoutTimeElementWhenDetectedAtIsDefault()
    {
        var finding = Assert.Single(OpsFindingsMapper.Map(
            new OpsFindingsListResponse
            {
                Findings =
                [
                    new OpsFindingResponse
                    {
                        Id = "storage-1",
                        Rule = "object-storage-unhealthy",
                        Severity = "Warning",
                        Title = "Object storage unavailable"
                    }
                ]
            }));

        using var ctx = new BunitContext();
        var card = ctx.Render<OpsFindingCard>(parameters => parameters.Add(component => component.Finding, finding));

        var detected = card.Find("[data-finding-detected='storage-1']");
        Assert.Equal("Detected unknown", detected.TextContent.Trim());
        Assert.Empty(detected.QuerySelectorAll("time"));
    }
}
