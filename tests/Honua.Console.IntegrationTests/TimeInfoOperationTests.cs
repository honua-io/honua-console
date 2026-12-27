using System.Net;
using System.Net.Http.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed class TimeInfoOperationTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    [Fact]
    public async Task GetTimeInfo_ReadsFromServiceSettings()
    {
        string? path = null;
        var settings = new HonuaAdminServiceSettingsResponse
        {
            ServiceName = "svc",
            TimeInfo = new HonuaAdminTimeInfoResponse
            {
                StartTimeField = "observed_at",
                EndTimeField = "observed_until",
                TrackIdField = "vehicle_id",
            },
        };
        var operation = new HonuaServerConsoleTimeInfoOperation(CreateClient(request =>
        {
            path = request.RequestUri?.AbsolutePath;
            return Ok(settings);
        }));

        var result = await operation.GetTimeInfoAsync("svc");

        Assert.True(result.Bound);
        Assert.Equal("/api/v1/admin/services/svc/settings", path);
        Assert.Equal("observed_at", result.StartTimeField);
        Assert.Equal("observed_until", result.EndTimeField);
        Assert.Equal("vehicle_id", result.TrackIdField);
    }

    [Fact]
    public void TimeInfoClient_DoesNotExposeRemovedServiceWidePutRoute()
    {
        var methodNames = typeof(IHonuaAdminOperateClient)
            .GetInterfaces()
            .Append(typeof(IHonuaAdminOperateClient))
            .SelectMany(t => t.GetMethods())
            .Select(m => m.Name)
            .ToArray();

        Assert.DoesNotContain("UpdateServiceTimeInfoAsync", methodNames);
        Assert.DoesNotContain(typeof(IConsoleTimeInfoOperation).GetMethods(), m => m.Name == "SetTimeInfoAsync");
    }

    [Fact]
    public async Task Unsupported_NeverCallsNetwork_AndReturnsMissingBinding()
    {
        var operation = new UnsupportedConsoleTimeInfoOperation();

        var read = await operation.GetTimeInfoAsync("svc");

        Assert.False(read.Bound);
        Assert.Contains("HONUA_SERVER_BASE_URL", read.Detail!, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Ok<T>(T data) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { success = true, data, timestamp = DateTimeOffset.UtcNow })
        };

    private static IHonuaAdminOperateClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubHandler(responder)) { BaseAddress = BaseAddress };
        return new HonuaAdminOperateHttpClient(httpClient, new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(responder(request));
        }
    }
}
