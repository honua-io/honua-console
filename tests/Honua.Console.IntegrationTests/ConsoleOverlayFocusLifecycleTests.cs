using Bunit;
using Honua.Console.Shell.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.IntegrationTests;

public sealed class ConsoleOverlayFocusLifecycleTests
{
    [Fact]
    public async Task DisposeBeforeModuleResolves_DoesNotActivateOverlay()
    {
        using var ctx = new Bunit.BunitContext();
        var import = new TaskCompletionSource<IJSObjectReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        var module = new TrackingJsObjectReference();
        ctx.Services.AddSingleton<IJSRuntime>(new DeferredImportJsRuntime(import.Task));

        var cut = ctx.Render<ConsoleOverlayFocusTrap>(parameters => parameters
            .AddChildContent("<button type=\"button\">Close</button>"));
        await cut.Instance.DisposeAsync();
        import.SetResult(module);
        await module.DisposedTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(module.Calls);
        Assert.True(module.Disposed);
    }

    private sealed class DeferredImportJsRuntime(Task<IJSObjectReference> importTask) : IJSRuntime
    {
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            (TValue)(object)await importTask;

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            (TValue)(object)await importTask;
    }

    private sealed class TrackingJsObjectReference : IJSObjectReference
    {
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Calls { get; } = [];
        public bool Disposed => _disposed.Task.IsCompleted;
        public Task DisposedTask => _disposed.Task;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);
            return ValueTask.FromResult<TValue>(default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add(identifier);
            return ValueTask.FromResult<TValue>(default!);
        }

        public ValueTask DisposeAsync()
        {
            _disposed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
