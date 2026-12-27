using System.Linq;
using Bunit;
using Bunit.TestDoubles;
using Honua.Console.Shell.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class UnsavedChangesGuardTests
{
    private static Bunit.BunitContext CreateContext()
    {
        var ctx = new Bunit.BunitContext();
        // Loose mode: the beforeunload module import + enable/disable void calls resolve to no-ops.
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    private static BunitNavigationManager Nav(Bunit.BunitContext ctx) =>
        (BunitNavigationManager)ctx.Services.GetRequiredService<NavigationManager>();

    [Fact]
    public void Dirty_AndOperatorDeclines_PreventsNavigation()
    {
        using var ctx = CreateContext();
        // confirm() returns false => operator chose to stay.
        ctx.JSInterop.Setup<bool>("confirm", _ => true).SetResult(false);

        ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        var nav = Nav(ctx);
        nav.NavigateTo("/studio/elsewhere");

        Assert.Equal(NavigationState.Prevented, nav.History.Last().State);
    }

    [Fact]
    public void Dirty_AndOperatorConfirms_AllowsNavigation()
    {
        using var ctx = CreateContext();
        // confirm() returns true => operator chose to leave.
        ctx.JSInterop.Setup<bool>("confirm", _ => true).SetResult(true);

        ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        var nav = Nav(ctx);
        nav.NavigateTo("/studio/elsewhere");

        Assert.Equal(NavigationState.Succeeded, nav.History.Last().State);
    }

    [Theory]
    [InlineData("/studio/forms/edit?form=a")]
    [InlineData("/studio/forms/edit?form=a#fields")]
    public void Dirty_NavigationToTheCurrentUrl_KeepsTheDraftWithoutPrompting(string target)
    {
        using var ctx = CreateContext();
        var nav = Nav(ctx);
        nav.NavigateTo("/studio/forms/edit?form=a");
        ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        nav.NavigateTo(target);

        Assert.Equal(NavigationState.Succeeded, nav.History.First().State);
        Assert.DoesNotContain(ctx.JSInterop.Invocations, i => i.Identifier == "confirm");
    }

    [Fact]
    public void Dirty_QueryChangeOnTheSamePath_StillPrompts()
    {
        using var ctx = CreateContext();
        ctx.JSInterop.Setup<bool>("confirm", _ => true).SetResult(false);
        var nav = Nav(ctx);
        nav.NavigateTo("/studio/forms/edit?form=a");
        ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        nav.NavigateTo("/studio/forms/edit?form=b");

        Assert.Equal(NavigationState.Prevented, nav.History.First().State);
    }

    [Fact]
    public void Clean_NeverPromptsAndAllowsNavigation()
    {
        using var ctx = CreateContext();
        // No confirm handler configured: if the guard prompted, the strict-by-default invocation would
        // surface. With clean state it must not invoke confirm at all.
        ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, false));

        var nav = Nav(ctx);
        nav.NavigateTo("/studio/elsewhere");

        Assert.Equal(NavigationState.Succeeded, nav.History.Last().State);
        Assert.DoesNotContain(ctx.JSInterop.Invocations, i => i.Identifier == "confirm");
    }

    [Fact]
    public void DirtyArmsBeforeUnload_CleanDisarms()
    {
        using var ctx = CreateContext();

        var cut = ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        // The beforeunload module is imported and enable() invoked when dirty.
        Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "enable");

        cut.Render(parameters => parameters.Add(p => p.IsDirty, false));
        Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "disable");
    }

    [Fact]
    public async Task Dispose_UnregistersLocationChangingHandler()
    {
        using var ctx = CreateContext();
        ctx.JSInterop.Setup<bool>("confirm", _ => true).SetResult(false);

        var cut = ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        await cut.Instance.DisposeAsync();

        // After dispose the handler is gone: a dirty-state navigation now proceeds unimpeded.
        var nav = Nav(ctx);
        nav.NavigateTo("/studio/after-dispose");

        Assert.Equal(NavigationState.Succeeded, nav.History.Last().State);
    }

    [Fact]
    public async Task DisposeDuringImport_NeverArmsBeforeUnload()
    {
        using var ctx = new Bunit.BunitContext();
        var import = new TaskCompletionSource<Microsoft.JSInterop.IJSObjectReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        var module = new TrackingJsObjectReference();
        var js = new DeferredImportJsRuntime(import.Task);
        ctx.Services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(js);

        var cut = ctx.Render<UnsavedChangesGuard>(parameters => parameters
            .Add(p => p.IsDirty, true));

        await cut.Instance.DisposeAsync();
        import.SetResult(module);
        await module.DisposedTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(module.Calls);
        Assert.True(module.Disposed);
    }

    [Fact]
    public void EnableAndDisable_PassDistinctInstanceToken()
    {
        using var ctx = CreateContext();

        var first = ctx.Render<UnsavedChangesGuard>(parameters => parameters.Add(p => p.IsDirty, true));
        var second = ctx.Render<UnsavedChangesGuard>(parameters => parameters.Add(p => p.IsDirty, true));

        var tokens = ctx.JSInterop.Invocations
            .Where(i => i.Identifier == "enable")
            .Select(i => i.Arguments[0]?.ToString())
            .ToArray();

        Assert.Equal(2, tokens.Length);
        Assert.NotEqual(tokens[0], tokens[1]);

        first.Render(parameters => parameters.Add(p => p.IsDirty, false));
        var disabled = Assert.Single(ctx.JSInterop.Invocations, i => i.Identifier == "disable");
        Assert.Equal(tokens[0], disabled.Arguments[0]?.ToString());
        Assert.NotNull(second);
    }

    private sealed class DeferredImportJsRuntime(Task<Microsoft.JSInterop.IJSObjectReference> importTask) : Microsoft.JSInterop.IJSRuntime
    {
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            var module = await importTask;
            return (TValue)(object)module;
        }

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            var module = await importTask.WaitAsync(cancellationToken);
            return (TValue)(object)module;
        }
    }

    private sealed class TrackingJsObjectReference : Microsoft.JSInterop.IJSObjectReference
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
