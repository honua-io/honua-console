using Honua.Console.Shell.Interop;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components;

// The number fields of one form. They share the script that tells invalid text from an emptied field.
public sealed class NumberFields(IJSRuntime js, Action invalidTextChanged) : IAsyncDisposable
{
    private readonly List<ClearableNumberInput> _fields = [];

    internal InputValidity Validity { get; } = new(js);

    internal int InvalidTextCount => _fields.Count(input => input.HoldsInvalidText);

    internal void Add(ClearableNumberInput field) => _fields.Add(field);

    internal void Remove(ClearableNumberInput field)
    {
        _fields.Remove(field);
        if (field.HoldsInvalidText) invalidTextChanged();
    }

    internal void ReportInvalidTextChange() => invalidTextChanged();

    // The names of the fields to correct. Null when the text of a field could not be read.
    internal async Task<string[]?> FindFieldsToCorrectAsync(ElementReference form)
    {
        if (!await CommitAsync()) return null;
        return await Validity.FindFieldsToCorrectAsync(form, ClearableNumberInput.NameAttribute) is { } invalid
            ? [.. invalid.Union(_fields.Where(field => field.HoldsUnusableNumber).Select(field => field.Name))]
            : null;
    }

    private async Task<bool> CommitAsync()
    {
        foreach (var field in _fields.ToArray())
        {
            await field.CommitAsync();
        }

        return _fields.TrueForAll(field => !field.HasUncommittedText);
    }

    public ValueTask DisposeAsync() => Validity.DisposeAsync();
}
