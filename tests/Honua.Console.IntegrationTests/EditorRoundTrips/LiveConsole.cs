using System.Collections.Concurrent;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.DependencyInjection;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed record SentWrite(Uri Target, int Status, string Answer)
{
    public bool Accepted => Status is >= 200 and < 300;
}

internal sealed class LiveConsole : BunitContext
{
    private const string ModuleFolder = "./_content/Honua.Console.Shell/";

    public LiveConsole(EditorRoundTripFixture server, params string[] fieldsWithInvalidText)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule($"{ModuleFolder}unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule($"{ModuleFolder}input-validity.js").Setup<string[]>("fieldsToCorrect", _ => true).SetResult(fieldsWithInvalidText);
        Services.AddSingleton<IHonuaServerBoundClientFactory>(new RecordingClientFactory(server, Writes));
        Services.AddSingleton<IConsoleAuthorityBindingValidator, SingleOperatorValidator>();
        Services.AddSingleton<IConsoleOperatorBearerProvider, SignedInOperator>();
        Services.AddSingleton<IConsoleEnvironmentProfileStore>(new InMemoryConsoleEnvironmentProfileStore(
            [new ConsoleEnvironmentProfile { Id = "live", DisplayName = "Live", ServerBaseUri = server.BaseAddress }]));
        Services.AddHonuaConsoleShell(new HonuaConsoleShellOptions
        {
            ServerBaseUrl = server.BaseAddress.AbsoluteUri,
            ServerAdminApiKey = server.Options.StudioAdminApiKey,
            ServerCredentialMode = "HeadlessService"
        });
    }

    public ConcurrentQueue<SentWrite> Writes { get; } = [];

    // Some clients send nothing without a signed-in operator. The recording handler signs every request itself.
    private sealed class SignedInOperator : IConsoleOperatorBearerProvider
    {
        public Task<ConsoleOperatorBearerResolution> ResolveAsync(ConsoleEnvironmentProfile profile, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleOperatorBearerResolution { AccessToken = "operator", HasInteractiveSession = true });
    }

    private sealed class RecordingClientFactory(EditorRoundTripFixture server, ConcurrentQueue<SentWrite> writes)
        : IHonuaServerBoundClientFactory
    {
        public HttpClient CreateServerBoundClient(Uri baseUri, TimeSpan? timeout = null) => Create(baseUri);

        public HttpClient CreatePublicClient(Uri baseUri, TimeSpan? timeout = null) => Create(baseUri);

        private HttpClient Create(Uri baseUri) =>
            new(new RecordingHandler(server.Options.StudioAdminApiKey!, writes)) { BaseAddress = baseUri };
    }

    private sealed class RecordingHandler(string adminApiKey, ConcurrentQueue<SentWrite> writes)
        : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Options.Set(ConsoleAuthorityRequestOptions.Resolved, SingleOperatorValidator.Binding);
            request.Headers.Authorization = null;
            request.Headers.Remove("X-API-Key");
            request.Headers.Add("X-API-Key", adminApiKey);
            var response = await base.SendAsync(request, cancellationToken);
            if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
            {
                await response.Content.LoadIntoBufferAsync(cancellationToken);
                writes.Enqueue(new SentWrite(
                    request.RequestUri!,
                    (int)response.StatusCode,
                    await response.Content.ReadAsStringAsync(cancellationToken)));
            }

            return response;
        }
    }
}
