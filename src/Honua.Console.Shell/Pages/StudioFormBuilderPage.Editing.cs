using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioFormBuilderPage
{
    private void OpenFormTargetSettings()
    {
        _selection = FormBuilderSelection.ForForm();
        _formSettingsTab = FormBuilderFormSettingsTab.General;
    }

    private void OpenFormOfflineSettings()
    {
        _selection = FormBuilderSelection.ForForm();
        _formSettingsTab = FormBuilderFormSettingsTab.Offline;
    }

    private void OpenLayerFieldsTab() => _paletteTab = FormBuilderPaletteTab.LayerFields;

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

        AppendField(preset.CreateField(CurrentTargetSection(), _editor.Fields));
    }

    private void AddFirstField() => AddPreset(FormBuilderDesignerCatalog.Presets[0]);

    private void AddFieldInSection(string sectionName)
    {
        if (_editor is null || _editor.IsPublished)
        {
            return;
        }

        AppendField(FormBuilderDesignerCatalog.Presets[0].CreateField(sectionName, _editor.Fields));
    }

    private void AppendField(StudioFormFieldEditor field)
    {
        InsertNewField(_editor!.Fields.Count, field);
        CleanupEmptySection(field.Group);
        _selection = FormBuilderSelection.ForField(_editor.Fields.Count - 1);
        _inspectorTab = FormBuilderInspectorTab.Basics;
        OnEdit();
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
        }
    }

    private void AddAllUnplacedLayerColumns()
    {
        if (_editor is null || _editor.IsPublished || _layerFields.Count == 0)
        {
            return;
        }

        var added = 0;
        var section = CurrentTargetSection();
        foreach (var col in _layerFields.Where(c => !c.Removed && FindFieldIndexByColumn(c.Name) < 0))
        {
            if (FormBuilderLayerMapper.FromLayerField(col, section, _editor.Fields) is { } field)
            {
                InsertNewField(_editor.Fields.Count, field);
                added++;
            }
        }

        if (added > 0)
        {
            CleanupEmptySection(section);
            _selection = FormBuilderSelection.ForField(_editor.Fields.Count - added);
            _inspectorTab = FormBuilderInspectorTab.Basics;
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
        var joinsExisting = targetIsEmptySection
            || _editor.Fields.Any(field => string.Equals(field.Group?.Trim(), trimmedNew, StringComparison.Ordinal))
            || (_editor.OriginalDocument?.Sections ?? []).Any(section =>
                !_editor.RemovedSectionIds.Contains(section.SectionId!)
                && string.Equals(FormBuilderMetadataCodec.ResolveSectionLabel(section), trimmedNew, StringComparison.Ordinal)
                && !(_editor.OriginalDocument?.Fields ?? []).Any(field =>
                    StudioFormSectionLayout.SectionIdOf(field, _editor.OriginalDocument?.Sections ?? []) == section.SectionId));

        if (targetIsEmptySection)
        {
            StudioFormSectionLayout.MergeInto(_editor, change.OldName, trimmedNew);
        }
        else
        {
            StudioFormSectionLayout.Rename(_editor, change.OldName, trimmedNew);
        }

        if (joinsExisting)
        {
            DropSectionMetadata(change.OldName);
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
