using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerDomainEditorModal
{
    [Parameter] public ConsoleLayerField? Field { get; set; }
    [Parameter] public bool Saving { get; set; }
    [Parameter] public ConsoleSetDomainResult? Result { get; set; }
    [Parameter] public EventCallback<ConsoleDomainAuthoring> OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    [Parameter] public EventCallback<int> UnsavedCountChanged { get; set; }

    private ConsoleLayerField? _seededField;
    private ConsoleDomainKind _domainKind = ConsoleDomainKind.None;
    private string _domainName = string.Empty;
    private List<CodedValueRow> _codedRows = [];
    private string _rangeMin = string.Empty;
    private string _rangeMax = string.Empty;
    private string _mergePolicy = string.Empty;
    private string _splitPolicy = string.Empty;
    private string _defaultValueText = string.Empty;
    private string _initialDefaultValueText = string.Empty;
    private string _submittedDefaultValueText = string.Empty;
    private bool _clearDefaultValue;
    private string? _validationError;
    private int _lastReportedUnsaved;

    private sealed class CodedValueRow
    {
        public string Code { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
    }

    protected override async Task OnParametersSetAsync()
    {
        if (Field is null)
        {
            if (_seededField is not null)
            {
                _seededField = null;
                _validationError = null;
                await EmitUnsavedCountAsync(0);
            }

            return;
        }

        if (!ReferenceEquals(_seededField, Field))
        {
            var wasReadAgain = _seededField?.Name == Field.Name;
            _seededField = Field;
            if (wasReadAgain) CompareDefaultValueWith(Field);
            else SeedFromField(Field);
            await EmitUnsavedCountAsync(ComputeDirtyCount());
        }
    }

    private void SeedFromField(ConsoleLayerField layerField)
    {
        _domainKind = layerField.DomainKind;
        _domainName = layerField.DomainName ?? string.Empty;
        _codedRows = layerField.CodedValues
            .Select(cv => new CodedValueRow { Code = cv.Code, Label = cv.Label })
            .ToList();
        if (_domainKind == ConsoleDomainKind.CodedValue && _codedRows.Count == 0)
        {
            _codedRows.Add(new CodedValueRow());
        }

        _rangeMin = layerField.RangeMin ?? string.Empty;
        _rangeMax = layerField.RangeMax ?? string.Empty;
        _mergePolicy = layerField.MergePolicy ?? string.Empty;
        _splitPolicy = layerField.SplitPolicy ?? string.Empty;
        _defaultValueText = _initialDefaultValueText = _submittedDefaultValueText = layerField.DefaultValueText ?? string.Empty;
        _clearDefaultValue = false;
        _validationError = null;
    }

    // The default value is only sent when it differs from the stored one.
    private void CompareDefaultValueWith(ConsoleLayerField stored)
    {
        var isUntouched = _defaultValueText == _initialDefaultValueText && _submittedDefaultValueText == _initialDefaultValueText;
        _initialDefaultValueText = stored.DefaultValueText ?? string.Empty;
        if (isUntouched) _defaultValueText = _initialDefaultValueText;
    }

    private Task OnDomainKindChangedAsync(ChangeEventArgs args)
    {
        if (Enum.TryParse<ConsoleDomainKind>(args.Value?.ToString(), ignoreCase: true, out var parsed))
        {
            _domainKind = parsed;
            if (_domainKind == ConsoleDomainKind.CodedValue && _codedRows.Count == 0)
            {
                _codedRows.Add(new CodedValueRow());
            }

            _validationError = null;
        }

        return OnDraftChangedAsync();
    }

    private Task OnDomainNameChangedAsync(string? value)
    {
        _domainName = value ?? string.Empty;
        return OnDraftChangedAsync();
    }

    private Task AddCodedRowAsync()
    {
        _codedRows.Add(new CodedValueRow());
        return OnDraftChangedAsync();
    }

    private Task RemoveCodedRowAsync(int index)
    {
        if (index >= 0 && index < _codedRows.Count)
        {
            _codedRows.RemoveAt(index);
        }

        return OnDraftChangedAsync();
    }

    private Task UpdateCodedRowCodeAsync(int index, string? value)
    {
        if (index >= 0 && index < _codedRows.Count)
        {
            _codedRows[index].Code = value ?? string.Empty;
        }

        return OnDraftChangedAsync();
    }

    private Task UpdateCodedRowLabelAsync(int index, string? value)
    {
        if (index >= 0 && index < _codedRows.Count)
        {
            _codedRows[index].Label = value ?? string.Empty;
        }

        return OnDraftChangedAsync();
    }

    private Task OnDefaultValueChangedAsync(string? value)
    {
        _defaultValueText = value ?? string.Empty;
        return OnDraftChangedAsync();
    }

    private Task OnClearDefaultChangedAsync(ChangeEventArgs args)
    {
        _clearDefaultValue = args.Value is bool b && b;
        return OnDraftChangedAsync();
    }

    private Task OnDraftChangedAsync()
    {
        _validationError = null;
        return EmitUnsavedCountAsync(ComputeDirtyCount());
    }

    private int ComputeDirtyCount()
    {
        if (_seededField is null)
        {
            return 0;
        }

        var count = 0;
        if (_domainKind != _seededField.DomainKind) count++;
        if (!string.Equals(_domainName, _seededField.DomainName ?? string.Empty, StringComparison.Ordinal)) count++;
        if (!string.Equals(_rangeMin, _seededField.RangeMin ?? string.Empty, StringComparison.Ordinal)) count++;
        if (!string.Equals(_rangeMax, _seededField.RangeMax ?? string.Empty, StringComparison.Ordinal)) count++;
        if (_domainKind != ConsoleDomainKind.None)
        {
            if (!string.IsNullOrWhiteSpace(_mergePolicy)
                && !string.Equals(_mergePolicy, _seededField.MergePolicy ?? string.Empty, StringComparison.Ordinal)) count++;
            if (!string.IsNullOrWhiteSpace(_splitPolicy)
                && !string.Equals(_splitPolicy, _seededField.SplitPolicy ?? string.Empty, StringComparison.Ordinal)) count++;
        }
        if (!string.Equals(_defaultValueText, _initialDefaultValueText, StringComparison.Ordinal)) count++;
        if (_clearDefaultValue) count++;
        if (_domainKind == ConsoleDomainKind.CodedValue && CodedValuesChanged()) count++;
        return count;
    }

    private bool CodedValuesChanged()
    {
        var currentCoded = _codedRows
            .Where(r => !IsBlankCodedRow(r))
            .Select(r => new ConsoleCodedValue(NormalizeCode(r.Code), (r.Label ?? string.Empty).Trim()))
            .ToArray();
        return !currentCoded.SequenceEqual(_seededField!.CodedValues);
    }

    private string NormalizeCode(string? raw)
    {
        var fieldType = _seededField?.Type ?? Field?.Type;
        return HonuaServerConsoleLayerFieldsOperation.IsNumericField(fieldType) || HonuaServerConsoleLayerFieldsOperation.IsBooleanField(fieldType)
            ? (raw ?? string.Empty).Trim()
            : raw ?? string.Empty;
    }

    private bool IsBlankCodedRow(CodedValueRow row)
    {
        var label = (row.Label ?? string.Empty).Trim();
        if (label.Length > 0 || !string.IsNullOrWhiteSpace(row.Code))
        {
            return false;
        }

        var code = NormalizeCode(row.Code);
        return _seededField is null
            || !_seededField.CodedValues.Any(cv => string.Equals(cv.Code, code, StringComparison.Ordinal));
    }

    private Task EmitUnsavedCountAsync(int count)
    {
        if (count == _lastReportedUnsaved)
        {
            return Task.CompletedTask;
        }

        _lastReportedUnsaved = count;
        return UnsavedCountChanged.InvokeAsync(count);
    }

    private Task HandleKeyDown(KeyboardEventArgs args) =>
        args.Key == "Escape" && !Saving ? CancelAsync() : Task.CompletedTask;

    private Task CancelAsync() => Saving ? Task.CompletedTask : OnCancel.InvokeAsync();

    private async Task SubmitAsync()
    {
        if (Field is null || Saving)
        {
            return;
        }

        _validationError = null;
        var codedValues = CollectValidatedCodedValues();
        if (_validationError is not null || !ValidateRangeBounds())
        {
            return;
        }

        _submittedDefaultValueText = _defaultValueText;
        await OnSave.InvokeAsync(BuildAuthoring(Field.Name, codedValues));
    }

    private IReadOnlyList<ConsoleCodedValue> CollectValidatedCodedValues()
    {
        if (_domainKind != ConsoleDomainKind.CodedValue)
        {
            return [];
        }

        var populated = new List<ConsoleCodedValue>();
        foreach (var row in _codedRows)
        {
            if (IsBlankCodedRow(row)) continue;
            var code = NormalizeCode(row.Code);
            var label = (row.Label ?? string.Empty).Trim();
            if (code.Length == 0)
            {
                _validationError = "Every coded value row must have a code.";
                return [];
            }

            populated.Add(new ConsoleCodedValue(code, label.Length == 0 ? code : label));
        }

        if (populated.Count == 0)
        {
            _validationError = "Add at least one coded value row, or set Domain type to None to clear the domain.";
        }

        return populated;
    }

    private bool ValidateRangeBounds()
    {
        if (_domainKind != ConsoleDomainKind.Range) return true;
        if (JsonNumberText.Parse(_rangeMin) is not { } minimum || JsonNumberText.Parse(_rangeMax) is not { } maximum)
        {
            _validationError = "Enter both a minimum and maximum value for the range domain.";
            return false;
        }

        if (!JsonNumberText.AreInOrder(minimum, maximum))
        {
            _validationError = "Range minimum must be less than or equal to maximum.";
            return false;
        }

        return true;
    }

    private ConsoleDomainAuthoring BuildAuthoring(string fieldName, IReadOnlyList<ConsoleCodedValue> codedValues)
    {
        var trimmedDefault = _defaultValueText.Trim();
        var defaultIntent = _clearDefaultValue
            ? ConsoleDefaultValueIntent.Clear
            : string.Equals(trimmedDefault, _initialDefaultValueText.Trim(), StringComparison.Ordinal)
                ? ConsoleDefaultValueIntent.Unchanged
                : trimmedDefault.Length == 0
                    ? ConsoleDefaultValueIntent.Clear
                    : ConsoleDefaultValueIntent.Set;

        return new ConsoleDomainAuthoring
        {
            FieldName = fieldName,
            DomainName = _domainKind == ConsoleDomainKind.None ? null : _domainName.Trim(),
            Kind = _domainKind,
            CodedValues = codedValues,
            RangeMin = _domainKind == ConsoleDomainKind.Range ? _rangeMin : null,
            RangeMax = _domainKind == ConsoleDomainKind.Range ? _rangeMax : null,
            MergePolicy = _domainKind == ConsoleDomainKind.None || string.IsNullOrWhiteSpace(_mergePolicy) ? null : _mergePolicy,
            SplitPolicy = _domainKind == ConsoleDomainKind.None || string.IsNullOrWhiteSpace(_splitPolicy) ? null : _splitPolicy,
            DefaultValueIntent = defaultIntent,
            DefaultValueText = defaultIntent == ConsoleDefaultValueIntent.Set ? trimmedDefault : null,
        };
    }

    private static bool IsCustomMergePolicy(string? policy) =>
        !string.IsNullOrWhiteSpace(policy)
        && policy is not ("esriMPTDefaultValue" or "esriMPTSumValues" or "esriMPTAreaWeighted");

    private static bool IsCustomSplitPolicy(string? policy) =>
        !string.IsNullOrWhiteSpace(policy)
        && policy is not ("esriSPTDefaultValue" or "esriSPTDuplicate" or "esriSPTGeometryRatio");
}
