using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Interop;

internal sealed class InputValidity(IJSRuntime js) : IAsyncDisposable
{
    private const string Module = "./_content/Honua.Console.Shell/input-validity.js";

    private Task<IJSObjectReference?>? _module;

    // Loaded ahead of its use, so that an input can be asked before the next click is handled. A load that failed is tried again.
    public async Task<IJSObjectReference?> LoadAsync()
    {
        var loading = _module ??= ImportAsync();
        var module = await loading;
        if (module is null && _module == loading) _module = null;
        return module;
    }

    // The names of the inputs that hold invalid text, or nothing although they are required. Null when the browser could not be asked.
    public async Task<string[]?> FindFieldsToCorrectAsync(ElementReference form, string nameAttribute)
    {
        try
        {
            return await LoadAsync() is { } module ? await module.InvokeAsync<string[]?>("fieldsToCorrect", form, nameAttribute) : null;
        }
        catch (Exception ex) when (ConsoleJsInterop.IsBenignFailure(ex))
        {
            return null;
        }
    }

    // Null when the browser could not be asked.
    public async Task<bool?> IsEmptiedAsync(ElementReference input)
    {
        try
        {
            return await LoadAsync() is IJSInProcessObjectReference module ? module.Invoke<bool>("isEmptied", input) : null;
        }
        catch (Exception ex) when (ConsoleJsInterop.IsBenignFailure(ex))
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_module is not null && await _module is { } module) await module.DisposeAsync();
        }
        catch (Exception ex) when (ConsoleJsInterop.IsBenignFailure(ex))
        {
        }
    }

    private async Task<IJSObjectReference?> ImportAsync()
    {
        try
        {
            return await new RetryingModuleImport(ModuleImportScriptError.Retry).LoadAsync(js, Module, CancellationToken.None);
        }
        catch (Exception ex) when (ConsoleJsInterop.IsBenignFailure(ex))
        {
            return null;
        }
    }
}
