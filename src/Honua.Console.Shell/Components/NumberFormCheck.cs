using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components;

// Checks the number fields of one form before its values are sent, and holds what it found.
public sealed class NumberFormCheck(IJSRuntime js, Action changed) : IAsyncDisposable
{
    private long _run;

    // What the form does with its values, as in "nothing was saved".
    public string Verb { get; init; } = "saved";

    public bool Running { get; private set; }

    public string? Message { get; private set; }

    public int InvalidTextCount => Fields.InvalidTextCount;

    internal NumberFields Fields { get; } = new(js, changed);

    internal NumberInputErrors? Errors { get; private set; }

    // Also false when the form was reset while the check ran.
    public async Task<bool> PassesAsync(ElementReference form)
    {
        Reset();
        Running = true;
        var run = _run;
        var names = await Fields.FindFieldsToCorrectAsync(form);
        if (run != _run) return false;
        Running = false;
        if (names is []) return true;
        Errors = new(names ?? [], Dismiss);
        Message = names is null
            ? $"The number fields could not be checked, so nothing was {Verb}. Try again."
            : $"Nothing was {Verb}. Correct the marked number fields.";
        return false;
    }

    public void Reset()
    {
        _run++;
        Running = false;
        Clear();
    }

    // Unlike a reset this leaves a running check alone, because that check commits typed text and so changes the form.
    public void Dismiss()
    {
        if (Message is null) return;
        Clear();
        changed();
    }

    public ValueTask DisposeAsync() => Fields.DisposeAsync();

    private void Clear()
    {
        Errors = null;
        Message = null;
    }
}
