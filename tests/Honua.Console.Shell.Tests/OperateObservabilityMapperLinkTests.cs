using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Shell.Tests.Components;

namespace Honua.Console.Shell.Tests;

public sealed class OperateObservabilityMapperLinkTests : ConsoleComponentTestBase
{
    private static ConsoleEnvironmentProfile CreateProfile() => new()
    {
        Id = "env-1",
        DisplayName = "Test Environment",
        ServerBaseUri = new Uri("https://honua.example/"),
    };

    [Fact]
    public void MapEvent_PreservesHttpHttpsAndRelativeProviderLinks_DropsDisallowedSchemes()
    {
        var ev = new OperateEventResponse
        {
            EventId = "ev-1",
            Kind = "audit",
            Severity = "info",
            Title = "Provider link test",
            OccurredAt = DateTimeOffset.Parse("2026-11-29T00:00:00Z"),
            ProviderLinks =
            [
                new OperateProviderLinkResponse { Provider = "grafana", Label = "HTTPS", Url = "https://metrics.example/d/1" },
                new OperateProviderLinkResponse { Provider = "local", Label = "HTTP", Url = "http://localhost:3000/d/1" },
                new OperateProviderLinkResponse { Provider = "api", Label = "Relative", Url = "/api/v1/admin/observability/events" },
                new OperateProviderLinkResponse { Provider = "xss", Label = "JS", Url = "javascript:alert(1)" },
                new OperateProviderLinkResponse { Provider = "xss", Label = "Data", Url = "data:text/html,<svg/onload=alert(1)>" },
                new OperateProviderLinkResponse { Provider = "xss", Label = "VB", Url = "vbscript:msgbox(1)" },
                new OperateProviderLinkResponse { Provider = "xss", Label = "ProtoRel", Url = "//evil.example/x" },
            ],
        };

        var mapped = OperateObservabilityMapper.MapEvent(ev, CreateProfile());

        Assert.Equal("https://metrics.example/d/1", mapped.RawEvidence[0].Href);
        Assert.Equal("http://localhost:3000/d/1", mapped.RawEvidence[1].Href);
        Assert.Equal("/api/v1/admin/observability/events", mapped.RawEvidence[2].Href);
        Assert.Equal(string.Empty, mapped.RawEvidence[3].Href);
        Assert.Equal(string.Empty, mapped.RawEvidence[4].Href);
        Assert.Equal(string.Empty, mapped.RawEvidence[5].Href);
        Assert.Equal(string.Empty, mapped.RawEvidence[6].Href);
    }

    [Fact]
    public void MapJobArtifacts_SanitizesProviderLinkSchemes()
    {
        var page = new ConsoleJobArtifactPageResponse
        {
            Items =
            [
                new ConsoleJobArtifact { ArtifactId = "a1", Label = "Safe", Availability = "available", ProviderLink = "https://storage.example/a1" },
                new ConsoleJobArtifact { ArtifactId = "a2", Label = "Rel", Availability = "available", ProviderLink = "/api/v1/admin/jobs/j1/artifacts/a2" },
                new ConsoleJobArtifact { ArtifactId = "a3", Label = "Bad", Availability = "available", ProviderLink = "javascript:alert(1)" },
            ],
        };

        var artifacts = OperateObservabilityMapper.MapJobArtifacts(page);

        Assert.Equal("https://storage.example/a1", artifacts[0].Href);
        Assert.Equal("/api/v1/admin/jobs/j1/artifacts/a2", artifacts[1].Href);
        Assert.Equal(string.Empty, artifacts[2].Href);
    }

    [Fact]
    public void MapJobSummary_DropsDisallowedRelatedLinkSchemes()
    {
        var summary = new ConsoleJobSummary
        {
            JobId = "job-1",
            Kind = "import",
            WorkloadName = "Import parcels",
            Status = "Running",
            CreatedAt = DateTimeOffset.Parse("2026-11-29T00:00:00Z"),
            Links = new ConsoleJobLinks
            {
                EventsByJob = "javascript:alert(1)",
                EventsByCorrelation = "/api/v1/admin/observability/events?correlationId=c1",
            },
        };

        var mapped = OperateObservabilityMapper.MapJobSummary(summary, CreateProfile());

        Assert.Single(mapped.RelatedObjects);
        Assert.Equal("/api/v1/admin/observability/events?correlationId=c1", mapped.RelatedObjects[0].Href);
    }

    [Fact]
    public void EvidenceList_RendersPlainTextWhenHrefIsUnsafeOrEmpty()
    {
        var cut = Render<EvidenceList>(parameters => parameters
            .Add(p => p.Items, [
                new OperateEvidenceLink("provider", "Safe Link", "https://metrics.example/d/1", "Allowed"),
                new OperateEvidenceLink("provider", "Unsafe Link", "javascript:alert(1)", "Blocked"),
                new OperateEvidenceLink("provider", "Empty Link", string.Empty, "Omitted"),
            ]));

        var anchors = cut.FindAll("a");
        Assert.Single(anchors);
        Assert.Equal("https://metrics.example/d/1", anchors[0].GetAttribute("href"));
        Assert.DoesNotContain("javascript:", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Unsafe Link", cut.Markup);
        Assert.Contains("Empty Link", cut.Markup);
    }
}
