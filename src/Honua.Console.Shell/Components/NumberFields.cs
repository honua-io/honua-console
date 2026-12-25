using Honua.Console.Shell.Interop;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components;

// The number fields of one form. They share the script that tells invalid text from an emptied field.
public sealed class NumberFields(IJSRuntime js) : IAsyncDisposable
{
    private readonly List<ClearableNumberInput> _fields = [];

    internal InputValidity Validity { get; } = new(js);

    internal void Add(ClearableNumberInput field) => _fields.Add(field);

    internal void Remove(ClearableNumberInput field) => _fields.Remove(field);

    // False when the text of a field could not be read.
    internal async Task<bool> CommitAsync()
    {
        foreach (var field in _fields.ToArray())
        {
            await field.CommitAsync();
        }

        return _fields.TrueForAll(field => !field.HasUncommittedText);
    }

    public ValueTask DisposeAsync() => Validity.DisposeAsync();
}
