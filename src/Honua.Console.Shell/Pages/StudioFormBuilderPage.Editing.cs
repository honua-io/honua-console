using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioFormBuilderPage
{
    private void OpenFormTargetSettings()
    {
        _selection = FormBuilderSelection.ForForm();
        _formSettingsTab = FormBuilderFormSettingsTab.General;
        _inspectorDrawerOpen = true;
        _paletteDrawerOpen = false;
        _mobilePane = FormBuilderMobilePane.Inspector;
    }

    private void OpenFormOfflineSettings()
    {
        _selection = FormBuilderSelection.ForForm();
        _formSettingsTab = FormBuilderFormSettingsTab.Offline;
        _readinessOpen = false;
        _inspectorDrawerOpen = true;
        _paletteDrawerOpen = false;
        _mobilePane = FormBuilderMobilePane.Inspector;
    }

    private void OpenLayerFieldsTab()
    {
        _paletteTab = FormBuilderPaletteTab.LayerFields;
        _paletteDrawerOpen = true;
        _inspectorDrawerOpen = false;
        _mobilePane = FormBuilderMobilePane.Fields;
    }

    private void OpenPreview() => _previewOpen = true;

    private void OpenInspect() => _inspectOpen = true;

    private string? CurrentTargetSection() =>
        _selection.Kind switch
        {
            FormBuilderSelectionKind.Section => _selection.SectionName,
            FormBuilderSelectionKind.Field when _editor is not null && _selection.FieldIndex >= 0 && _selection.FieldIndex < _editor.Fields.Count =>
                _editor.Fields[_selection.FieldIndex].Group,
            _ => null
        };

    private IReadOnlyList<string> GetAllSectionNames() =>
        _editor is null
            ? []
            : _editor.Fields
                .Select(f => f.Group?.Trim())
                .Concat(_emptySections.Select(s => s.Trim()))
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.Ordinal)
                .ToArray()!;

    private void AddPreset(FormBuilderFieldPreset preset)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        if (preset.IsSectionPreset)
        {
            AddNewSection();
            return;
        }

        InsertFieldAfterSelection(preset.CreateField(CurrentTargetSection(), _editor.Fields));
        _mobilePane = FormBuilderMobilePane.Canvas;
        _paletteDrawerOpen = false;
    }

    private void AddFirstField() => AddPreset(FormBuilderDesignerCatalog.Presets[0]);

    private void AddFieldInSection(string sectionName)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        AppendFieldToSection(FormBuilderDesignerCatalog.Presets[0].CreateField(sectionName, _editor.Fields));
    }

    private void AppendField(StudioFormFieldEditor field) => InsertFieldAfterSelection(field);

    private void InsertFieldAfterSelection(StudioFormFieldEditor field) =>
        InsertFieldAt(field, FindInsertIndexAfterSelection(field.Group));

    private void AppendFieldToSection(StudioFormFieldEditor field) =>
        InsertFieldAt(field, FindSectionEndIndex(field.Group));

    private void InsertFieldAt(StudioFormFieldEditor field, int insertIndex)
    {
        InsertNewField(insertIndex, field);
        CleanupEmptySection(field.Group);
        _selection = FormBuilderSelection.ForField(insertIndex);
        _inspectorTab = FormBuilderInspectorTab.Basics;
        OnEdit();
    }

    private int FindInsertIndexAfterSelection(string? sectionName)
    {
        var normalized = (sectionName ?? string.Empty).Trim();
        if (_selection.Kind == FormBuilderSelectionKind.Field
            && _selection.FieldIndex >= 0
            && _selection.FieldIndex < _editor!.Fields.Count
            && string.Equals((_editor.Fields[_selection.FieldIndex].Group ?? string.Empty).Trim(), normalized, StringComparison.Ordinal))
        {
            return _selection.FieldIndex + 1;
        }

        return FindSectionEndIndex(normalized);
    }

    private int FindSectionEndIndex(string? sectionName)
    {
        var normalized = (sectionName ?? string.Empty).Trim();
        if (normalized.Length > 0)
        {
            for (var i = _editor!.Fields.Count - 1; i >= 0; i--)
            {
                if (string.Equals((_editor.Fields[i].Group ?? string.Empty).Trim(), normalized, StringComparison.Ordinal))
                {
                    return i + 1;
                }
            }
        }

        return _editor!.Fields.Count;
    }

    private void InsertNewField(int index, StudioFormFieldEditor field)
    {
        _editor!.Fields.Insert(index, field);
        _editor.AcceptAttachmentsOf(field);
        StudioFormSectionRule.Join(_editor.Fields, field);
    }

    private void AddNewSection()
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        var name = FormBuilderDesignerCatalog.GenerateUniqueSectionName("New Section", GetAllSectionNames());
        _emptySections.Add(name);
        _sectionMeta[name] = new FormBuilderSectionMeta { Name = name };
        _selection = FormBuilderSelection.ForSection(name);
        _paletteDrawerOpen = false;
        _mobilePane = FormBuilderMobilePane.Canvas;
    }

    private void ApplyInspectionTemplate()
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        foreach (var field in FormBuilderTemplates.CreateInspectionTemplateFields())
        {
            field.FieldId = FormBuilderDesignerCatalog.GenerateUniqueFieldId(field.FieldId, _editor.Fields);
            InsertNewField(_editor.Fields.Count, field);
        }

        _selection = FormBuilderSelection.ForField(0);
        _inspectorTab = FormBuilderInspectorTab.Basics;
        OnEdit();
    }

    private void OnLayerColumnClicked(ConsoleLayerField column)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        var existingIndex = FindFieldIndexByColumn(column.Name);
        if (existingIndex >= 0)
        {
            _selection = FormBuilderSelection.ForField(existingIndex);
            _inspectorTab = FormBuilderInspectorTab.Basics;
            return;
        }

        if (FormBuilderLayerMapper.FromLayerField(column, CurrentTargetSection(), _editor.Fields) is { } field)
        {
            AppendField(field);
            _mobilePane = FormBuilderMobilePane.Canvas;
            _paletteDrawerOpen = false;
        }
    }

    private void AddAllUnplacedLayerColumns()
    {
        if (_editor is null || _editor.IsPublished || _layerFields.Count == 0)
        {
            return;
        }

        var added = 0;
        var firstAddedIndex = -1;
        var section = CurrentTargetSection();
        var insertIndex = FindSectionEndIndex(section);
        foreach (var col in _layerFields.Where(c => !c.Removed && FindFieldIndexByColumn(c.Name) < 0))
        {
            if (FormBuilderLayerMapper.FromLayerField(col, section, _editor.Fields) is { } field)
            {
                InsertNewField(insertIndex, field);
                if (firstAddedIndex < 0)
                {
                    firstAddedIndex = insertIndex;
                }

                insertIndex++;
                added++;
            }
        }

        if (added > 0)
        {
            CleanupEmptySection(section);
            _selection = FormBuilderSelection.ForField(firstAddedIndex);
            _inspectorTab = FormBuilderInspectorTab.Basics;
            _mobilePane = FormBuilderMobilePane.Canvas;
            _paletteDrawerOpen = false;
            OnEdit();
        }
    }

    private int FindFieldIndexByColumn(string columnName) =>
        _editor!.Fields.FindIndex(f =>
            string.Equals(f.TargetField?.Trim(), columnName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.FieldId?.Trim(), columnName, StringComparison.OrdinalIgnoreCase));

    private void MoveField((int FromIndex, int Delta) move)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        var toIndex = move.FromIndex + move.Delta;
        if (move.FromIndex < 0 || move.FromIndex >= _editor.Fields.Count || toIndex < 0 || toIndex >= _editor.Fields.Count)
        {
            return;
        }

        var item = _editor.Fields[move.FromIndex];
        var targetGroup = _editor.Fields[toIndex].Group;
        if (!string.Equals((item.Group ?? string.Empty).Trim(), (targetGroup ?? string.Empty).Trim(), StringComparison.Ordinal))
        {
            StudioFormSectionRule.Move(_editor.Fields, item, targetGroup);
        }

        _editor.Fields.RemoveAt(move.FromIndex);
        _editor.Fields.Insert(toIndex, item);
        _selection = FormBuilderSelection.ForField(toIndex);
        OnEdit();
    }

    private void DuplicateField(int index)
    {
        if (_editor is null || _editor.IsPublished || index < 0 || index >= _editor.Fields.Count)
        {
            return;
        }

        var clone = FormBuilderTemplates.CloneField(_editor.Fields[index], _editor.Fields);
        _editor.Fields.Insert(index + 1, clone);
        _editor.AcceptAttachmentsOf(clone);
        _selection = FormBuilderSelection.ForField(index + 1);
        OnEdit();
    }

    private void ToggleFieldRequired(int index)
    {
        if (_editor is null || _editor.IsPublished || index < 0 || index >= _editor.Fields.Count)
        {
            return;
        }

        var field = _editor.Fields[index];
        field.Required = !field.Required;
        _selection = FormBuilderSelection.ForField(index);
        OnEdit();
    }

    private void DeleteFieldAt(int index)
    {
        if (_editor is null || _editor.IsPublished || index < 0 || index >= _editor.Fields.Count)
        {
            return;
        }

        _editor.Fields.RemoveAt(index);
        _selection = _editor.Fields.Count == 0
            ? FormBuilderSelection.ForForm()
            : FormBuilderSelection.ForField(Math.Min(index, _editor.Fields.Count - 1));
        OnEdit();
    }

    private void RenameSection((string OldName, string NewName) change)
    {
        var trimmedNew = change.NewName.Trim();
        if (_editor is null || _editor.IsPublished || string.IsNullOrEmpty(trimmedNew)
            || string.Equals(change.OldName, trimmedNew, StringComparison.Ordinal))
        {
            return;
        }

        var targetIsEmptySection = _emptySections.Any(s => string.Equals(s, trimmedNew, StringComparison.Ordinal));
        bool joinsExisting;
        if (targetIsEmptySection)
        {
            StudioFormSectionLayout.MergeInto(_editor, change.OldName, trimmedNew);
            joinsExisting = true;
        }
        else
        {
            joinsExisting = StudioFormSectionLayout.Rename(_editor, change.OldName, trimmedNew);
        }

        if (joinsExisting)
        {
            DropSectionMetadata(change.OldName);
            if (_editor.Fields.Any(field => string.Equals(field.Group?.Trim(), trimmedNew, StringComparison.Ordinal)))
            {
                CleanupEmptySection(trimmedNew);
            }
        }
        else
        {
            TransferSectionMetadata(change.OldName, trimmedNew);
        }

        _selection = FormBuilderSelection.ForSection(trimmedNew);
        OnEdit();
    }

    private void DropSectionMetadata(string sectionName)
    {
        _emptySections.RemoveAll(s => string.Equals(s, sectionName, StringComparison.Ordinal));
        _editor!.SectionDescriptions.Remove(sectionName);
        _sectionMeta.Remove(sectionName);
    }

    private void TransferSectionMetadata(string oldName, string newName)
    {
        var emptyIdx = _emptySections.FindIndex(s => string.Equals(s, oldName, StringComparison.Ordinal));
        if (emptyIdx >= 0)
        {
            _emptySections[emptyIdx] = newName;
        }

        if (_editor!.SectionDescriptions.Remove(oldName, out var desc))
        {
            _editor.SectionDescriptions[newName] = desc;
        }

        if (_sectionMeta.Remove(oldName, out var meta))
        {
            _sectionMeta[newName] = meta with { Name = newName };
        }
    }

    private void UpdateSectionDescription((string SectionName, string Description) change)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        _editor.SectionDescriptions[change.SectionName] = string.IsNullOrWhiteSpace(change.Description)
            ? string.Empty
            : change.Description;

        OnEdit();
    }

    private void UpdateSectionMeta(FormBuilderSectionMeta meta)
    {
        if (!string.IsNullOrWhiteSpace(meta.Name))
        {
            _sectionMeta[meta.Name] = meta;
        }
    }

    private void UpdateSectionVisibility((string SectionName, string DependsOn, string Operator, string Value) update)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        StudioFormSectionRule.Change(
            _editor.Fields,
            update.SectionName,
            new FormBuilderVisibilitySpec(update.DependsOn, update.Operator, update.Value));
        OnEdit();
    }

    private void DeleteSection(string sectionName)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        StudioFormSectionLayout.Remove(_editor, sectionName);
        _emptySections.RemoveAll(s => string.Equals(s, sectionName, StringComparison.Ordinal));
        _editor.SectionDescriptions.Remove(sectionName);
        _sectionMeta.Remove(sectionName);
        _selection = _editor.Fields.Count > 0 ? FormBuilderSelection.ForField(0) : FormBuilderSelection.ForForm();
        OnEdit();
    }

    private void CleanupEmptySection(string? sectionName)
    {
        if (!string.IsNullOrWhiteSpace(sectionName))
        {
            _emptySections.RemoveAll(s => string.Equals(s, sectionName.Trim(), StringComparison.Ordinal));
        }
    }
}
