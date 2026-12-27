using System.Net;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Honua.Console.Shell.Tests;

public sealed class AuditClientHardeningTests
{
    [Fact]
    public async Task CreateRole_MalformedSuccessBody_DoesNotClaimServerUnreachable()
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{not-json", Encoding.UTF8, "application/json")
        }))
        {
            BaseAddress = new Uri("https://honua.test/")
        };
        var client = new HttpAdminAccessClient(http);

        var result = await client.CreateRoleAsync("editors", "Editors");

        Assert.False(result.Succeeded);
        Assert.Equal("Unreadable response", result.State);
        Assert.DoesNotContain("Could not reach", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportsList_LargeErrorBody_PreservesHttpStatusMapping()
    {
        var oversized = new string('x', 80 * 1024);
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent(oversized, Encoding.UTF8, "text/plain")
        }))
        {
            BaseAddress = new Uri("https://honua.test/")
        };
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "env-1",
            DisplayName = "Test",
            ServerBaseUri = new Uri("https://honua.test/")
        };
        var sessions = new InMemoryConsoleAccountSessionStore();
        var access = new ConsoleServerAccess
        {
            Profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id),
            Sessions = sessions,
            OperatorBearer = new ConsoleOperatorBearerProvider(sessions, new UnavailableConsoleOperatorBearerExchange(), TimeProvider.System)
        };
        var client = new HttpConsoleExportsClient(http, access);

        var result = await client.ListAsync();

        Assert.Equal(OperateSectionStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task FolderRead_MalformedJson_ReturnsUnavailableInsteadOfThrowing()
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{broken", Encoding.UTF8, "application/json")
        }))
        {
            BaseAddress = new Uri("https://honua.test/")
        };
        using var client = new ServerConsoleFolderClient(http, new FixedAuthority());

        var result = await client.ReadAsync();

        Assert.False(result.IsAllowed);
        Assert.Equal(OperateSectionStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task SseRealtimeClient_EscapesTopicQueryValue()
    {
        Uri? captured = null;
        using var handler = new StubHandler(req =>
        {
            captured = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://honua.test/") };
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "env-1",
            DisplayName = "Test",
            ServerBaseUri = new Uri("https://honua.test/"),
            TransportCapabilities = new ConsoleEnvironmentTransportCapabilities { BrowserRealtime = true }
        };
        await using var client = new TestSseClient(new SseClientConfig
        {
            Http = http,
            Profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id),
            Authority = new FixedAuthority(),
            Topic = "alerts&extra=1"
        });

        await client.StartAsync();
        for (var i = 0; i < 50 && captured is null; i++)
        {
            await Task.Delay(10);
        }

        Assert.NotNull(captured);
        Assert.Equal("?topics=alerts%26extra%3D1", captured!.Query);
    }

    private sealed record SseClientConfig
    {
        public required HttpClient Http { get; init; }
        public required IConsoleEnvironmentProfileStore Profiles { get; init; }
        public required IConsoleAuthorityBindingValidator Authority { get; init; }
        public required string Topic { get; init; }
    }

    private sealed class TestSseClient(SseClientConfig config)
        : SseConsoleRealtimeClient(config.Http, config.Profiles, config.Authority, NullLogger.Instance, config.Topic)
    {
        protected override void Dispatch(string kind, string data)
        {
        }
    }

    private sealed class FixedAuthority : IConsoleAuthorityBindingValidator
    {
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("binding-1");
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(binding == "binding-1");
        public Task<ConsoleAuthorityCheck> CheckWithServerAsync(string binding, CancellationToken cancellationToken = default) =>
            Task.FromResult(ConsoleAuthorityCheck.Current);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
