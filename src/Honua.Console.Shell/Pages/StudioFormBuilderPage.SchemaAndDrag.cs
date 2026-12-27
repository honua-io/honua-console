using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Validation;

namespace Honua.Console.Shell.Pages;

public partial class StudioFormBuilderPage
{
    private void SelectInitialTarget()
    {
        if (_editor is null)
        {
            _selection = FormBuilderSelection.ForForm();
            return;
        }

        for (var i = 0; i < _editor.Fields.Count; i++)
        {
            if (TrySelectFieldWithErrors(i))
            {
                return;
            }
        }

        _selection = _editor.Fields.Count > 0
            ? FormBuilderSelection.ForField(0)
            : FormBuilderSelection.ForForm();
        _inspectorTab = FormBuilderInspectorTab.Basics;
    }

    private bool TrySelectFieldWithErrors(int index)
    {
        if (_validation.Errors(StudioFormFieldKeys.FieldId(index)).Count > 0
            || _validation.Errors(StudioFormFieldKeys.FieldDefaultValue(index)).Count > 0
            || _validation.Errors(StudioFormFieldKeys.FieldAttachmentMaxCount(index)).Count > 0)
        {
            _selection = FormBuilderSelection.ForField(index);
            _inspectorTab = FormBuilderInspectorTab.Basics;
            return true;
        }

        if (_validation.Errors(StudioFormFieldKeys.FieldRangeMin(index)).Count > 0
            || _validation.Errors(StudioFormFieldKeys.FieldChoices(index)).Count > 0)
        {
            _selection = FormBuilderSelection.ForField(index);
            _inspectorTab = FormBuilderInspectorTab.Choices;
            return true;
        }

        if (_validation.Errors(StudioFormFieldKeys.FieldVisibilityDependsOn(index)).Count > 0)
        {
            _selection = FormBuilderSelection.ForField(index);
            _inspectorTab = FormBuilderInspectorTab.Logic;
            return true;
        }

        return false;
    }

    private void ClampFieldSelection()
    {
        if (_editor is null)
        {
            return;
        }

        if (_selection.Kind == FormBuilderSelectionKind.Field
            && (_selection.FieldIndex < 0 || _selection.FieldIndex >= _editor.Fields.Count))
        {
            _selection = _editor.Fields.Count > 0
                ? FormBuilderSelection.ForField(0)
                : FormBuilderSelection.ForForm();
        }
    }

    private void SelectTarget(FormBuilderSelection next)
    {
        _selection = next;
        if (next.Kind == FormBuilderSelectionKind.Field)
        {
            _inspectorTab = FormBuilderInspectorTab.Basics;
        }
    }

    private async Task LoadSchemaAndServicesInBackgroundAsync(long visit)
    {
        await Task.WhenAll(
            LoadLayerFieldsForVisitAsync(visit),
            LoadAvailableServicesForVisitAsync(visit));
        if (visit == _viewGeneration)
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task LoadAvailableServicesForVisitAsync(long visit)
    {
        if (PublicationNav is not { } nav || _availableServices.Count > 0)
        {
            return;
        }

        try
        {
            var result = await nav.ReadServicesAsync(HonuaAdminCatalogQuery.First, CancellationToken.None);
            if (visit == _viewGeneration && result.IsAllowed && result.Value is { } page)
            {
                _availableServices = (page.Items ?? [])
                    .Select(s => s?.ServiceName ?? string.Empty)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
        catch
        {
            // Optional discovery enhancement; manual ServiceId input remains available.
        }
    }

    private void StartDragPreset(FormBuilderFieldPreset preset)
    {
        _dragPreset = preset;
        _dragLayerColumn = null;
        _dragFieldIndex = null;
    }

    private void StartDragLayerColumn(ConsoleLayerField column)
    {
        _dragPreset = null;
        _dragLayerColumn = column;
        _dragFieldIndex = null;
    }

    private void StartDragField(int index)
    {
        _dragPreset = null;
        _dragLayerColumn = null;
        _dragFieldIndex = index;
    }

    private void ClearDragState()
    {
        _dragPreset = null;
        _dragLayerColumn = null;
        _dragFieldIndex = null;
    }

    private void DropBeforeField(int targetIndex)
    {
        if (_editor is null || _editor.IsPublished || targetIndex < 0 || targetIndex >= _editor.Fields.Count)
        {
            ClearDragState();
            return;
        }

        var targetGroup = _editor.Fields[targetIndex].Group;
        if (_dragFieldIndex is { } sourceIndex)
        {
            ReorderDraggedField(sourceIndex, targetIndex, targetGroup);
        }
        else if (_dragPreset is { } preset)
        {
            InsertDraggedPreset(preset, targetIndex, targetGroup);
        }
        else if (_dragLayerColumn is { } column)
        {
            InsertDraggedField(FormBuilderLayerMapper.FromLayerField(column, targetGroup, _editor.Fields), targetIndex);
        }

        ClearDragState();
    }

    private void InsertDraggedField(StudioFormFieldEditor? field, int targetIndex)
    {
        if (field is null)
        {
            return;
        }

        InsertNewField(targetIndex, field);
        _selection = FormBuilderSelection.ForField(targetIndex);
        OnEdit();
    }

    private void ReorderDraggedField(int sourceIndex, int targetIndex, string targetGroup)
    {
        if (sourceIndex == targetIndex || sourceIndex < 0 || sourceIndex >= _editor!.Fields.Count)
        {
            return;
        }

        var moved = _editor.Fields[sourceIndex];
        StudioFormSectionRule.Move(_editor.Fields, moved, targetGroup);
        _editor.Fields.RemoveAt(sourceIndex);
        var insertAt = sourceIndex < targetIndex ? targetIndex - 1 : targetIndex;
        _editor.Fields.Insert(insertAt, moved);
        _selection = FormBuilderSelection.ForField(insertAt);
        OnEdit();
    }

    private void InsertDraggedPreset(FormBuilderFieldPreset preset, int targetIndex, string targetGroup)
    {
        if (preset.IsSectionPreset)
        {
            AddNewSection();
            return;
        }

        InsertDraggedField(preset.CreateField(targetGroup, _editor!.Fields), targetIndex);
    }

    private void DropIntoSection(string sectionName)
    {
        if (_editor is null || _editor.IsPublished)
        {
            ClearDragState();
            return;
        }

        if (_dragFieldIndex is { } sourceIndex && sourceIndex >= 0 && sourceIndex < _editor.Fields.Count)
        {
            MoveDraggedFieldIntoSection(sourceIndex, sectionName);
        }
        else if (_dragPreset is { } preset && !preset.IsSectionPreset)
        {
            AppendFieldToSection(preset.CreateField(sectionName, _editor.Fields));
        }
        else if (_dragLayerColumn is { } column
            && FormBuilderLayerMapper.FromLayerField(column, sectionName, _editor.Fields) is { } field)
        {
            AppendFieldToSection(field);
        }

        ClearDragState();
    }

    private void MoveDraggedFieldIntoSection(int sourceIndex, string sectionName)
    {
        var moved = _editor!.Fields[sourceIndex];
        var targetGroup = sectionName.Trim();
        StudioFormSectionRule.Move(_editor.Fields, moved, sectionName);
        _editor.Fields.RemoveAt(sourceIndex);

        var insertAt = FindSectionDropIndex(targetGroup, sourceIndex);
        _editor.Fields.Insert(insertAt, moved);
        CleanupEmptySection(sectionName);
        _selection = FormBuilderSelection.ForField(insertAt);
        OnEdit();
    }

    private int FindSectionDropIndex(string targetGroup, int sourceIndex)
    {
        var firstInSection = -1;
        var lastInSection = -1;
        for (var i = 0; i < _editor!.Fields.Count; i++)
        {
            if (string.Equals((_editor.Fields[i].Group ?? string.Empty).Trim(), targetGroup, StringComparison.Ordinal))
            {
                if (firstInSection < 0)
                {
                    firstInSection = i;
                }

                lastInSection = i;
            }
        }

        return firstInSection < 0
            ? Math.Min(sourceIndex, _editor.Fields.Count)
            : sourceIndex <= firstInSection
                ? firstInSection
                : lastInSection + 1;
    }

    private void DropAtEnd()
    {
        if (_editor is null || _editor.IsPublished)
        {
            ClearDragState();
            return;
        }

        if (_dragFieldIndex is { } sourceIndex && sourceIndex >= 0 && sourceIndex < _editor.Fields.Count)
        {
            var moved = _editor.Fields[sourceIndex];
            StudioFormSectionRule.Move(_editor.Fields, moved, sectionName: null);
            _editor.Fields.RemoveAt(sourceIndex);
            _editor.Fields.Add(moved);
            _selection = FormBuilderSelection.ForField(_editor.Fields.Count - 1);
            OnEdit();
        }
        else if (_dragPreset is { } preset)
        {
            AddPreset(preset);
        }
        else if (_dragLayerColumn is { } column)
        {
            OnLayerColumnClicked(column);
        }

        ClearDragState();
    }
}
