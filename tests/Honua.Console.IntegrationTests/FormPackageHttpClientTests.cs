using System.Net;
using System.Net.Http.Json;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

// Caller cancellation propagates, while an HttpClient timeout becomes Unavailable.
public sealed class FormPackageHttpClientTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    [Fact]
    public async Task ListPackages_WhenCallerCancels_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var client = CreateClient(new BlockUntilCancelledHandler());

        // The caller's token is already cancelled, so the call must throw rather than swallow the
        // cancellation into an Unavailable result the caller would read as a transport failure.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListPackagesAsync(cts.Token));
    }

    [Fact]
    public async Task ListPackages_OnHttpClientTimeout_ReturnsUnavailable()
    {
        using var client = CreateClient(new BlockUntilCancelledHandler(), TimeSpan.FromMilliseconds(50));

        // The HttpClient timeout fires (not the caller's token, which is None), which is a transport failure,
        // so it must map to Unavailable instead of propagating as a cancellation the caller never requested.
        var result = await client.ListPackagesAsync(CancellationToken.None);

        Assert.NotNull(result.Issue);
        Assert.Equal("Unavailable", result.Issue!.State);
    }

    [Fact]
    public async Task Publish_WhenServerReturnsValidationFailure_PreservesValidationBody()
    {
        var validation = new HonuaFormPackageValidationResult
        {
            IsValid = false,
            Issues =
            [
                new HonuaFormValidationIssue
                {
                    Code = "target.missing",
                    Severity = "error",
                    FieldId = "asset_id",
                    Message = "Target field asset_id is missing."
                }
            ]
        };
        using var client = CreateClient(new StaticResponseHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(validation)
        }));

        var result = await client.PublishAsync("form-1", 2);

        Assert.NotNull(result.Issue);
        Assert.Equal("Rejected", result.Issue!.State);
        Assert.Equal(400, result.Issue.StatusCode);
        Assert.NotNull(result.Data?.Validation);
        Assert.False(result.Data!.Validation!.IsValid);
        var issue = Assert.Single(result.Data.Validation.Issues);
        Assert.Equal("target.missing", issue.Code);
        Assert.Equal("asset_id", issue.FieldId);
    }

    public static TheoryData<string, Func<HonuaFormPackageHttpClient, Task>> Calls() => new()
    {
        { "list", client => client.ListPackagesAsync() },
        { "create", client => client.CreateDraftAsync(new HonuaFormPackageDocument()) },
        { "current", client => client.GetCurrentAsync("tree survey") },
        { "versions", client => client.ListVersionsAsync("tree survey") },
        { "version", client => client.GetVersionAsync("tree survey", 2) },
        { "update", client => client.UpdateDraftAsync("tree survey", 2, "\"2\"", new HonuaFormPackageDocument()) },
        { "validate", client => client.ValidateAsync("tree survey", 2) },
        { "publish", client => client.PublishAsync("tree survey", 2) },
        { "reopen", client => client.ReopenAsync("tree survey", 2) },
        { "offline policy", client => client.GetOfflinePolicyAsync("tree survey") },
    };

    [Theory]
    [MemberData(nameof(Calls), DisableDiscoveryEnumeration = true)]
    public async Task EachCall_UsesARouteTheServerLists(string name, Func<HonuaFormPackageHttpClient, Task> call)
    {
        var requests = new List<HttpRequestMessage>();
        using var client = CreateClient(new StaticResponseHandler(request =>
        {
            requests.Add(request);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        await call(client);

        var request = Assert.Single(requests);
        Assert.True(ServerFormRoutes.Maps(request), $"{name}: {request.Method} {request.RequestUri} is not a form route of the server.");
    }

    private static HonuaFormPackageHttpClient CreateClient(HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = BaseAddress };
        if (timeout is { } value)
        {
            httpClient.Timeout = value;
        }

        return new HonuaFormPackageHttpClient(httpClient, new HonuaFormPackageClientOptions(BaseAddress));
    }

    private sealed class BlockUntilCancelledHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Never completes on its own: the request ends only when the linked token (caller cancel or the
            // HttpClient timeout) fires, exactly like a real in-flight request being cancelled.
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class StaticResponseHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responseFactory;

        public StaticResponseHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        {
            _responseFactory = responseFactory;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responseFactory(request));
    }
}
