using System.Net;
using System.Text;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ConsoleOperateObservabilityClientTests
{
    [Theory]
    [InlineData("Export")]
    [InlineData("TileExport")]
    [InlineData("TileCache")]
    public async Task GetJobDetail_OffersTheFreshlySignedDownloadForAFileProducingJob(string kind)
    {
        const string signed = "https://bucket.example/exports/exp-1.zip?X-Amz-Signature=abc";
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/jobs/exp-1" => Json($$"""{"jobId":"exp-1","kind":"{{kind}}","status":"Succeeded"}"""),
            "/api/v1/admin/jobs/exp-1/artifacts" => Json("""{"items":[{"artifactId":"redacted-1a2b","availability":"Redacted","message":"Artifact reference is not safe to expose."}]}"""),
            "/api/v1/admin/operations/exp-1" => Json($$"""{"jobId":"exp-1","status":"Completed","downloadUrl":"{{signed}}"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        var job = (await CreateClient(handler).GetJobDetailAsync("exp-1")).Value!;

        var download = Assert.Single(job.Artifacts, artifact => artifact.Href == signed);
        Assert.Equal("Download", download.Label);
    }

    [Fact]
    public async Task GetJobDetail_OffersTheDownloadEvenWhenTheArtifactListCannotBeRead()
    {
        const string signed = "https://bucket.example/exports/exp-1.zip?X-Amz-Signature=abc";
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/jobs/exp-1" => Json("""{"jobId":"exp-1","kind":"Export","status":"Succeeded"}"""),
            "/api/v1/admin/operations/exp-1" => Json($$"""{"jobId":"exp-1","status":"Completed","downloadUrl":"{{signed}}"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        });

        var job = (await CreateClient(handler).GetJobDetailAsync("exp-1")).Value!;

        Assert.Equal(OperateSectionStatus.Allowed, job.ArtifactsStatus);
        Assert.Single(job.Artifacts, artifact => artifact.Href == signed);
    }

    [Fact]
    public async Task GetJobDetail_DoesNotAskForADownloadForOtherJobs()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/jobs/gp-1" => Json("""{"jobId":"gp-1","kind":"Geoprocessing","status":"Succeeded"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        await CreateClient(handler).GetJobDetailAsync("gp-1");

        Assert.DoesNotContain(handler.Requests, request => request.RequestUri!.AbsolutePath.StartsWith("/api/v1/admin/operations/", StringComparison.Ordinal));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
