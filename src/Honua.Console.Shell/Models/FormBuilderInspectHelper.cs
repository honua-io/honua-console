using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Shell.Models;

public static class FormBuilderInspectHelper
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string SerializePackageJson(StudioFormEditorState editor)
    {
        var document = StudioFormPackageMapper.ToDocument(editor);
        return JsonSerializer.Serialize(document, PrettyJsonOptions);
    }

    public static (IReadOnlyList<FormBuilderXlsSurveyRow> Survey, IReadOnlyList<FormBuilderXlsChoiceRow> Choices)
        BuildXlsFormPreview(StudioFormEditorState editor)
    {
        var survey = new List<FormBuilderXlsSurveyRow>();
        var choices = new List<FormBuilderXlsChoiceRow>();

        string? openGroup = null;
        foreach (var field in editor.Fields)
        {
            openGroup = TransitionGroup(survey, openGroup, (field.Group ?? string.Empty).Trim());
            AppendFieldRows(survey, choices, field);
        }

        if (!string.IsNullOrEmpty(openGroup))
        {
            survey.Add(new FormBuilderXlsSurveyRow { Type = "end_group" });
        }

        return (survey, choices);
    }

    private static string? TransitionGroup(List<FormBuilderXlsSurveyRow> survey, string? openGroup, string nextGroup)
    {
        if (string.Equals(nextGroup, openGroup ?? string.Empty, StringComparison.Ordinal))
        {
            return openGroup;
        }

        if (!string.IsNullOrEmpty(openGroup))
        {
            survey.Add(new FormBuilderXlsSurveyRow { Type = "end_group" });
        }

        if (string.IsNullOrEmpty(nextGroup))
        {
            return null;
        }

        survey.Add(new FormBuilderXlsSurveyRow
        {
            Type = "begin_group",
            Name = FormBuilderDesignerCatalog.SanitizeSlug(nextGroup, "group"),
            Label = nextGroup,
            Appearance = "field-list"
        });
        return nextGroup;
    }

    private static void AppendFieldRows(
        List<FormBuilderXlsSurveyRow> survey,
        List<FormBuilderXlsChoiceRow> choices,
        StudioFormFieldEditor field)
    {
        var appearance = FormBuilderDesignerCatalog.ResolveEffectiveAppearance(field);
        var parsedChoices = FormBuilderDesignerCatalog.ParseChoiceRows(field.Choices);
        var listName = parsedChoices.Count > 0
            ? $"{FormBuilderDesignerCatalog.SanitizeSlug(field.FieldId, "choices")}_list"
            : null;
        var xlsType = MapXlsType(field, appearance, listName);
        if (listName is not null && xlsType.StartsWith("select_", StringComparison.Ordinal))
        {
            foreach (var choice in parsedChoices)
            {
                choices.Add(new FormBuilderXlsChoiceRow(listName, choice.Code, choice.Label));
            }
        }

        survey.Add(new FormBuilderXlsSurveyRow
        {
            Type = xlsType,
            Name = string.IsNullOrWhiteSpace(field.FieldId) ? "unnamed" : field.FieldId.Trim(),
            Label = string.IsNullOrWhiteSpace(field.Label) ? field.FieldId : field.Label,
            Hint = field.Hint,
            Required = field.Required ? "yes" : string.Empty,
            Relevant = BuildXlsRelevant(field),
            Appearance = MapXlsAppearance(appearance)
        });
    }

    private static string MapXlsType(StudioFormFieldEditor field, string appearance, string? choiceListName) =>
        appearance switch
        {
            "decimal" => "decimal",
            "number" => "integer",
            "date" => "date",
            "datetime" => "dateTime",
            "gps" => "geopoint",
            "photo" or "signature" => "image",
            "barcode" => "barcode",
            "info" => "note",
            "checkboxes" when choiceListName is not null => $"select_multiple {choiceListName}",
            "dropdown" or "radio" or "toggle" when choiceListName is not null => $"select_one {choiceListName}",
            _ => field.Type switch
            {
                "integer" => "integer",
                "number" => "decimal",
                "date" => "date",
                "datetime" => "dateTime",
                "geometry" => "geopoint",
                "attachment" => "image",
                "choice" when choiceListName is not null => $"select_one {choiceListName}",
                _ => "text"
            }
        };

    private static string MapXlsAppearance(string appearance) =>
        appearance switch
        {
            "multiline" => "multiline",
            "dropdown" => "minimal",
            "radio" => "horizontal-compact",
            "signature" => "signature",
            "info" => "note",
            _ => string.Empty
        };

    private static string BuildXlsRelevant(StudioFormFieldEditor field)
    {
        if (string.IsNullOrWhiteSpace(field.VisibilityDependsOn))
        {
            return string.Empty;
        }

        var dep = $"${{{field.VisibilityDependsOn.Trim()}}}";
        var val = field.VisibilityValue?.Trim() ?? string.Empty;
        return (field.VisibilityOperator ?? "equals").Trim().ToLowerInvariant() switch
        {
            "notequals" => $"{dep} != '{val}'",
            "contains" => $"contains({dep}, '{val}')",
            "isempty" => $"{dep} = ''",
            "isnotempty" => $"{dep} != ''",
            "gt" => $"{dep} > {val}",
            "gte" => $"{dep} >= {val}",
            "lt" => $"{dep} < {val}",
            "lte" => $"{dep} <= {val}",
            "in" => $"selected({dep}, '{val}')",
            _ => $"{dep} = '{val}'"
        };
    }
}
