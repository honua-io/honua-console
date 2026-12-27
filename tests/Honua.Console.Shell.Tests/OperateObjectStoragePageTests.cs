using Bunit;
using Bunit.TestDoubles;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class OperateObjectStoragePageTests
{
    private static readonly Guid ConnectionId = Guid.Parse("6f1b2c9e-0000-4000-8000-000000000001");

    [Fact]
    public void AddNeedsTheSetupLinkBeforeTestOrCreate()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-123",
            QuickCreateUrl = "https://console.example/quick",
            RoleNamePrefix = "honua-connection-"
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();

        Fill(page);
        Assert.True(page.Find("[data-object-storage-create]").HasAttribute("disabled"));

        page.Find("[data-object-storage-setup]").Click();

        Assert.Equal(("imagery-2026", "ortho/"), Assert.Single(client.SetupCalls));
        Assert.Contains("ext-123", page.Find("[data-object-storage-setup-result]").TextContent, StringComparison.Ordinal);
        Assert.Equal("https://console.example/quick", page.Find("[data-object-storage-quick-create]").GetAttribute("href"));
        Assert.Empty(page.FindAll("[data-object-storage-manual-role]"));
        Assert.False(page.Find("[data-object-storage-create]").HasAttribute("disabled"));
        V4PagePreview.Capture("operate-object-storage-new", page.Markup);
    }

    [Fact]
    public void SetupWithoutQuickCreateLinkShowsManualRoleInstructions()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-manual-123",
            QuickCreateUrl = null,
            RoleNamePrefix = "honua-connection-"
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);

        page.Find("[data-object-storage-setup]").Click();

        Assert.Contains("ext-manual-123", page.Find("[data-object-storage-setup-result]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-object-storage-quick-create]"));
        var manual = page.Find("[data-object-storage-manual-role]").TextContent;
        Assert.Contains("Quick-create is not configured on this installation", manual, StringComparison.Ordinal);
        Assert.Contains("honua-connection-", manual, StringComparison.Ordinal);
        Assert.Contains("honua-connection-imagery-2026", manual, StringComparison.Ordinal);
        Assert.Contains("sts:AssumeRole", manual, StringComparison.Ordinal);
        Assert.Contains("sts:ExternalId", manual, StringComparison.Ordinal);
        Assert.Contains("ext-manual-123", manual, StringComparison.Ordinal);
        Assert.Contains("s3:GetObject", manual, StringComparison.Ordinal);
        Assert.Contains("arn:aws:s3:::imagery-2026/ortho/*", manual, StringComparison.Ordinal);
        Assert.Contains("s3:ListBucket", manual, StringComparison.Ordinal);
        Assert.Contains("s3:GetBucketLocation", manual, StringComparison.Ordinal);
        Assert.Contains("s3:GetBucketRequestPayment", manual, StringComparison.Ordinal);
        Assert.Contains("arn:aws:s3:::imagery-2026", manual, StringComparison.Ordinal);
        Assert.Contains("Connections__ObjectStorage__QuickCreateTemplateUrl", manual, StringComparison.Ordinal);
        Assert.Contains("Connections__ObjectStorage__TrustedPrincipalArn", manual, StringComparison.Ordinal);
        Assert.Contains("Connections__ObjectStorage__InstallationId", manual, StringComparison.Ordinal);
        Assert.False(page.Find("[data-object-storage-create]").HasAttribute("disabled"));
    }

    [Fact]
    public void ManualRoleStepsNameTheTrustedPrincipalAndInstallationTag()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-trust-1",
            RoleNamePrefix = "honua-connection-",
            TrustedPrincipalArn = "arn:aws:iam::123456789012:role/honua-server-task",
            InstallationId = "8d3c1f0a-1111-4222-8333-944445555666"
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);

        page.Find("[data-object-storage-setup]").Click();

        Assert.Contains("arn:aws:iam::123456789012:role/honua-server-task", page.Find("[data-object-storage-trusted-principal]").TextContent, StringComparison.Ordinal);
        var tag = page.Find("[data-object-storage-installation-tag]").TextContent;
        Assert.Contains("honua-installation", tag, StringComparison.Ordinal);
        Assert.Contains("8d3c1f0a-1111-4222-8333-944445555666", tag, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-object-storage-unknown-value-note]"));
    }

    [Fact]
    public void ManualRoleStepsShowServerNotesForUnknownValues()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-unknown-1",
            RoleNamePrefix = "honua-connection-",
            UnknownValueNotes =
            [
                "This server does not know the principal to trust.",
                "This server does not know its installation id."
            ]
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);

        page.Find("[data-object-storage-setup]").Click();

        var notes = page.FindAll("[data-object-storage-unknown-value-note]").Select(note => note.TextContent).ToArray();
        Assert.Equal(["This server does not know the principal to trust.", "This server does not know its installation id."], notes);
        Assert.Contains("<InstallationId>", page.Find("[data-object-storage-installation-tag]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void SetupWithoutPrefixScopesManualPermissionsToEntireBucket()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-root-456",
            QuickCreateUrl = null,
            RoleNamePrefix = "honua-connection-"
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        page.Find("[data-object-storage-field='bucket']").Input("county.imagery");

        page.Find("[data-object-storage-setup]").Click();

        var manual = page.Find("[data-object-storage-manual-role]").TextContent;
        Assert.Contains("honua-connection-county-imagery", manual, StringComparison.Ordinal);
        Assert.Contains("arn:aws:s3:::county.imagery/*", manual, StringComparison.Ordinal);
        Assert.DoesNotContain("arn:aws:s3:::county.imagery//*", manual, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingTheBucketAsksForANewSetupLink()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-123" });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-field='bucket']").Input("other-bucket");

        Assert.Empty(page.FindAll("[data-object-storage-setup-result]"));
        Assert.True(page.Find("[data-object-storage-create]").HasAttribute("disabled"));
    }

    [Fact]
    public void TestThenCreateSendTheDraftWithTheExternalId()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-123" });
        client.Test = OperateSectionResult<ObjectStorageTestResponse>.Allowed(new ObjectStorageTestResponse { IsHealthy = true, Message = "Listed ortho/a.tif." });
        client.Connection = OperateSectionResult<ObjectStorageConnectionResponse>.Allowed(new ObjectStorageConnectionResponse { Id = ConnectionId, Name = "imagery" });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-test]").Click();
        Assert.Contains("Bucket reachable", page.Find("[data-object-storage-test-result]").TextContent, StringComparison.Ordinal);
        page.Find("[data-object-storage-create]").Click();

        var draft = Assert.Single(client.ConnectionCalls);
        Assert.Equal(Assert.Single(client.TestCalls), draft);
        Assert.Equal("object-storage", draft.Kind);
        Assert.Equal("ext-123", draft.ExternalId);
        Assert.Equal("us-west-2", draft.Region);
        Assert.EndsWith($"/operate/connections/{ConnectionId:D}/objects",
            page.Find("[data-object-storage-created] a").GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public void RefusedCreateShowsTheReason()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-123" });
        client.Connection = OperateSectionResult<ObjectStorageConnectionResponse>.Denied(OperateSectionStatus.Rejected, "Requester-pays buckets are not supported.");
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-create]").Click();

        Assert.Contains("Requester-pays buckets are not supported.", page.Find("[data-object-storage-create-failed]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ACreatedConnectionCannotBeAddedTwice()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-123" });
        client.Connection = OperateSectionResult<ObjectStorageConnectionResponse>.Allowed(new ObjectStorageConnectionResponse { Id = ConnectionId, Name = "imagery" });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-create]").Click();

        Assert.True(page.Find("[data-object-storage-create]").HasAttribute("disabled"));
        Assert.Single(client.ConnectionCalls);
    }

    [Fact]
    public async Task ASetupReplyForAnEditedBucketIsDropped()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        var pending = new TaskCompletionSource<OperateSectionResult<ObjectStorageSetupResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingSetup = pending.Task;
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-field='bucket']").Input("other-bucket");
        pending.SetResult(OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-old" }));
        await Task.Yield();

        page.WaitForAssertion(() => Assert.False(page.Find("[data-object-storage-setup]").HasAttribute("disabled")));
        Assert.Empty(page.FindAll("[data-object-storage-setup-result]"));
        Assert.True(page.Find("[data-object-storage-create]").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://console.example/quick")]
    public void OnlyAnHttpsQuickCreateLinkIsRendered(string url)
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse { ExternalId = "ext-123", QuickCreateUrl = url });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);

        page.Find("[data-object-storage-setup]").Click();

        Assert.Contains("ext-123", page.Find("[data-object-storage-setup-result]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-object-storage-quick-create]"));
        Assert.NotEmpty(page.FindAll("[data-object-storage-manual-role]"));
    }

    [Fact]
    public void BrowserListsFoldersAndDetectedKindsUnderThePrefix()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Listing = OperateSectionResult<ObjectStorageBrowseResponse>.Allowed(new ObjectStorageBrowseResponse
        {
            Bucket = "imagery-2026",
            Prefix = "ortho/2026/",
            Folders = ["ortho/2026/north/"],
            Objects = [new ObjectStorageObjectResponse { Key = "ortho/2026/a.tif", Kind = "cog", Bytes = 2048 },
                       new ObjectStorageObjectResponse { Key = "ortho/2026/notes.txt", Kind = "other", Bytes = 10 }],
            Truncated = true
        });
        context.Services.GetRequiredService<BunitNavigationManager>().NavigateTo($"operate/connections/{ConnectionId:D}/objects?prefix=ortho%2F2026%2F");

        var page = context.Render<OperateConnectionObjectsPage>(parameters => parameters.Add(p => p.ConnectionId, ConnectionId));

        Assert.Equal((ConnectionId, "ortho/2026/"), Assert.Single(client.BrowseCalls));
        Assert.Contains("imagery-2026", page.Find("h1").TextContent, StringComparison.Ordinal);
        Assert.EndsWith("?prefix=ortho%2F2026%2Fnorth%2F", page.Find("[data-objects-folder] a").GetAttribute("href"), StringComparison.Ordinal);
        Assert.Contains("Cloud-optimized GeoTIFF", page.Find("[data-objects-file='ortho/2026/a.tif']").TextContent, StringComparison.Ordinal);
        Assert.Contains("2 KB", page.Find("[data-objects-file='ortho/2026/a.tif']").TextContent, StringComparison.Ordinal);
        Assert.Contains("Other", page.Find("[data-objects-file='ortho/2026/notes.txt']").TextContent, StringComparison.Ordinal);
        Assert.NotNull(page.Find("[data-objects-truncated]"));
        Assert.DoesNotContain("can be used as a source", page.Markup, StringComparison.Ordinal);
        var cogServing = page.Find("[data-objects-cog-serving]").TextContent;
        Assert.Contains("Web Mercator (EPSG:3857) on the Web Mercator tile grid", cogServing, StringComparison.Ordinal);
        Assert.Contains("says why and how to fix", cogServing, StringComparison.Ordinal);
        Assert.DoesNotContain("GDAL", page.Markup, StringComparison.Ordinal);
        var trail = page.FindAll("[data-objects-breadcrumb] a").Select(link => link.TextContent).ToArray();
        Assert.Equal(["Bucket root", "ortho", "2026"], trail);
        V4PagePreview.Capture("operate-connection-objects", page.Markup);
    }

    [Fact]
    public void BrowserShowsAnUnreadableBucket()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Listing = OperateSectionResult<ObjectStorageBrowseResponse>.Denied(OperateSectionStatus.Forbidden, "The role cannot list this bucket.");

        var page = context.Render<OperateConnectionObjectsPage>(parameters => parameters.Add(p => p.ConnectionId, ConnectionId));

        Assert.Contains("The role cannot list this bucket.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-objects-file]"));
    }

    [Fact]
    public void FailedBucketTestWithoutMessageDoesNotClaimKeyWasListed()
    {
        using var fixture = new ExportsPageFixture();
        var (context, client) = (fixture.Context, fixture.Client);
        client.Setup = OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
        {
            ExternalId = "ext-123",
            RoleNamePrefix = "honua-connection-"
        });
        client.Test = OperateSectionResult<ObjectStorageTestResponse>.Allowed(new ObjectStorageTestResponse
        {
            IsHealthy = false,
            Message = null
        });
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-test]").Click();

        var result = page.Find("[data-object-storage-test-result]");
        Assert.Equal("alert", result.GetAttribute("role"));
        Assert.Contains("Bucket not reachable", result.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Honua listed one key in the bucket.", result.TextContent, StringComparison.Ordinal);
        Assert.Contains("The bucket check failed without a diagnostic message.", result.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ThrownTestAndCreateExceptionsSurfaceAsAlerts()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<IConsoleExportsClient>(new ThrowingObjectStorageExportsClient());
        var page = context.Render<OperateConnectionObjectStorageNewPage>();
        Fill(page);
        page.Find("[data-object-storage-setup]").Click();

        page.Find("[data-object-storage-test]").Click();
        page.WaitForAssertion(() =>
        {
            var result = page.Find("[data-object-storage-test-result]");
            Assert.Equal("alert", result.GetAttribute("role"));
            Assert.Contains("Bucket not reachable", result.TextContent, StringComparison.Ordinal);
        });

        page.Find("[data-object-storage-create]").Click();
        page.WaitForAssertion(() =>
        {
            var failed = page.Find("[data-object-storage-create-failed]");
            Assert.Equal("alert", failed.GetAttribute("role"));
            Assert.Contains("Connection not added", failed.TextContent, StringComparison.Ordinal);
        });
    }

    private sealed class ThrowingObjectStorageExportsClient : IConsoleExportsClient
    {
        public Task<OperateSectionResult<ObjectStorageSetupResponse>> GetObjectStorageSetupAsync(string bucket, string prefix, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<ObjectStorageSetupResponse>.Allowed(new ObjectStorageSetupResponse
            {
                ExternalId = "ext-err",
                RoleNamePrefix = "honua-connection-"
            }));

        public Task<OperateSectionResult<ObjectStorageTestResponse>> TestObjectStorageAsync(ObjectStorageConnectionRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Test blew up");

        public Task<OperateSectionResult<ObjectStorageConnectionResponse>> CreateObjectStorageAsync(ObjectStorageConnectionRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Create blew up");

        public Task<OperateSectionResult<ExportListResponse>> ListAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OperateSectionResult<ExportResponse>> GetAsync(string exportId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OperateSectionResult<ExportResponse>> CreateAsync(ExportCreateRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OperateSectionResult<ExportResponse>> UnpublishAsync(string exportId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OperateSectionResult<ObjectStorageBrowseResponse>> BrowseAsync(Guid connectionId, string prefix, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private static void Fill(IRenderedComponent<OperateConnectionObjectStorageNewPage> page)
    {
        page.Find("[data-object-storage-field='name']").Input("imagery");
        page.Find("[data-object-storage-field='bucket']").Input("imagery-2026");
        page.Find("[data-object-storage-field='prefix']").Input("ortho/");
        page.Find("[data-object-storage-field='region']").Input("us-west-2");
        page.Find("[data-object-storage-field='role']").Input("arn:aws:iam::123456789012:role/honua-connection-imagery");
    }
}
