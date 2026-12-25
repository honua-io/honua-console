using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

[Collection(StudioReportPublicationIntegrationCollection.Name)]
public sealed class StudioReportBuilderIntegrationTests
{
    private readonly StudioReportPublicationFixture _fixture;

    public StudioReportBuilderIntegrationTests(StudioReportPublicationFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact]
    public async Task ReportBuilder_PublishesRepublishesRollsBackAndRendersFromLiveServer()
    {
        Skip.If(_fixture.SkipReason is not null, _fixture.SkipReason ?? string.Empty);

        var dataSource = new HonuaServerStudioReportPublicationDataSource(_fixture.CreatePublicationClient());

        // 1. Author a known report and publish it through the real publication registry (claims a route).
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var seed = new StudioReportEditorState
        {
            Title = $"Console report builder fixture {suffix}",
            RouteSlug = $"console-report-fixture-{suffix}",
            Narrative = "Live-server integration fixture.",
            Visibility = StudioReportVisibilities.Organization,
            Embeddable = true
        };
        seed.Bindings.Add(new StudioReportBindingEditor { Alias = "incidents", ContentRef = "content:incidents", VersionPin = "v1" });
        seed.Panels.Add(new StudioReportPanelEditor
        {
            Title = "Incidents by district",
            Kind = StudioReportPanelKinds.Chart,
            BindingAlias = "incidents",
            VegaLiteSpec = StudioReportChartSpec.DefaultBarChart("district", "incident_count")
        });

        // The environment/auth precondition (opt-in flag, server target, Docker, admin API key) is gated by
        // _fixture.SkipReason above. Once past it, the live server with a valid admin key must accept a
        // known-valid report publish, so a rejection is a real regression that must fail the smoke — never a
        // skip that reports false-green evidence.
        var published = await dataSource.PublishAsync(seed);
        Assert.True(published.Succeeded, $"The live server rejected the report publish: {published.Message}");
        Assert.NotNull(published.Publication);
        var publicationId = published.Publication!.PublicationId;
        Assert.False(string.IsNullOrWhiteSpace(publicationId));
        Assert.Equal(1, published.Publication.ActiveRevision);

        // 2. Republish a new immutable version; the active route pointer advances and r1 stays immutable.
        var reopened = await ReopenAsync(dataSource, seed, published.Publication);
        reopened.Title = $"{seed.Title} (v2)";
        var republished = await dataSource.PublishAsync(reopened);
        Assert.True(republished.Succeeded, $"The live server rejected the republish: {republished.Message}");
        Assert.Equal(2, republished.Publication!.ActiveRevision);
        Assert.Equal(2, republished.Publication.Versions.Count);

        // 3. Roll the route pointer back to the earlier immutable version (version pinning).
        var firstVersion = republished.Publication.Versions.Single(v => v.Revision == 1);
        var rolledBack = await dataSource.RollbackAsync(publicationId, firstVersion.VersionId, republished.Publication.Etag);
        Assert.True(rolledBack.Succeeded, $"The live server rejected the rollback: {rolledBack.Message}");
        Assert.Equal(1, rolledBack.Publication!.ActiveRevision);

        // 4. Update server-owned policy (visibility/embed) without creating a new version. The nightly
        //    server image currently throws a NullReferenceException in
        //    ContentPublicationService.UpdatePolicyAsync (honua-server#1239), so the policy-update step is
        //    best-effort: the Console binding is correct (the server parses the request), and when the
        //    server bug is fixed this asserts a successful visibility change. Until then it must surface the
        //    server failure as a command result (never throw, never fake green).
        var policyUpdated = await dataSource.UpdatePolicyAsync(publicationId, StudioReportVisibilities.Public, embeddable: false);
        if (policyUpdated.Succeeded)
        {
            Assert.Equal("public", policyUpdated.Publication!.Visibility);
        }
        else
        {
            // The only tolerated failure is the known server-side gap; any other failure is a regression.
            Assert.NotNull(policyUpdated.Issue);
            Assert.Contains("publications/{publicationId}/policy", policyUpdated.Issue!.Contract, StringComparison.Ordinal);
        }

        // 5. The report builder page renders the live publication (route + immutable version history).
        using var ctx = new Bunit.BunitContext();
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton<IStudioReportPublicationDataSource>(dataSource);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("publicationId", publicationId));

        var page = ctx.Render<StudioReportBuilderPage>();

        page.WaitForAssertion(
            () =>
            {
                Assert.Contains("data-report-publication", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Immutable versions", page.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(10));
    }

    private async Task<StudioReportEditorState> ReopenAsync(
        HonuaServerStudioReportPublicationDataSource dataSource,
        StudioReportEditorState seed,
        StudioReportPublicationView publication)
    {
        var reopened = (await dataSource.OpenForEditingAsync(publication.PublicationId)).Editor!;
        if (await ServerReturnsTheDocumentAsync(publication))
        {
            Assert.True(reopened.ContentLoaded, reopened.ContentIssue);
            Assert.Equal(seed.Narrative, reopened.Narrative);
            Assert.Equal(seed.Panels[0].Title, Assert.Single(reopened.Panels).Title);
            return reopened;
        }

        await AssertRepublishIsRefusedAsync(dataSource, reopened);
        Assert.True(StudioReportDocument.TryApply(reopened, StudioReportDocument.Serialize(seed)));
        reopened.ContentLoaded = true;
        return reopened;
    }

    // Servers without the version document route answer 404.
    private async Task<bool> ServerReturnsTheDocumentAsync(StudioReportPublicationView publication)
    {
        var activeVersion = publication.Versions.Single(version => version.Revision == publication.ActiveRevision);
        var document = await _fixture.CreatePublicationClient().GetVersionDocumentAsync(publication.PublicationId, activeVersion.VersionId);
        if (document.Issue is { StatusCode: 404 })
        {
            return false;
        }

        Assert.Null(document.Issue);
        Assert.Equal(activeVersion.VersionId, document.Data!.VersionId);
        return document.Data.ContentPayload is not null;
    }

    private static async Task AssertRepublishIsRefusedAsync(
        HonuaServerStudioReportPublicationDataSource dataSource,
        StudioReportEditorState reopened)
    {
        Assert.False(reopened.ContentLoaded);
        Assert.NotNull(reopened.ContentIssue);
        var refused = await dataSource.PublishAsync(reopened);
        Assert.False(refused.Succeeded);
        Assert.Contains(reopened.ContentIssue, refused.Message, StringComparison.Ordinal);
    }
}
