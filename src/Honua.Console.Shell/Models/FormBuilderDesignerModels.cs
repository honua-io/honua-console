using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public enum FormBuilderSelectionKind
{
    Form,
    Section,
    Field
}

public sealed record FormBuilderSelection(
    FormBuilderSelectionKind Kind,
    int FieldIndex = -1,
    string? SectionName = null)
{
    public static FormBuilderSelection ForForm() => new(FormBuilderSelectionKind.Form);

    public static FormBuilderSelection ForSection(string sectionName) =>
        new(FormBuilderSelectionKind.Section, -1, sectionName);

    public static FormBuilderSelection ForField(int fieldIndex) =>
        new(FormBuilderSelectionKind.Field, fieldIndex);
}

public enum FormBuilderPaletteTab
{
    FieldTypes,
    LayerFields
}

public enum FormBuilderInspectorTab
{
    Basics,
    Choices,
    Logic
}

public enum FormBuilderFormSettingsTab
{
    General,
    Offline,
    MediaPrivacy
}

public enum FormBuilderPreviewDevice
{
    Mobile,
    Desktop
}

public enum FormBuilderInspectTab
{
    Json,
    XlsForm
}

public sealed record FormBuilderFieldPreset(
    string Id,
    string Label,
    string Subtitle,
    string Category,
    string IconKey,
    string WireType,
    string Appearance,
    string DefaultFieldPrefix,
    string DefaultLabel,
    string DefaultDomainKind = "none",
    string DefaultChoices = "",
    bool DefaultReadOnly = false,
    string DefaultHint = "")
{
    public bool IsSectionPreset => string.Equals(Id, "section", StringComparison.Ordinal);

    public StudioFormFieldEditor CreateField(
        string? sectionName,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var fieldId = FormBuilderDesignerCatalog.GenerateUniqueFieldId(DefaultFieldPrefix, existingFields);
        var isAttachment = string.Equals(WireType, "attachment", StringComparison.OrdinalIgnoreCase);

        return new StudioFormFieldEditor
        {
            FieldId = fieldId,
            Label = DefaultLabel,
            Group = sectionName ?? string.Empty,
            Type = WireType,
            TargetField = isAttachment ? string.Empty : fieldId,
            Appearance = Appearance,
            DomainKind = DefaultDomainKind,
            Choices = DefaultChoices,
            ReadOnly = DefaultReadOnly,
            Hint = DefaultHint,
            AttachmentMaxCount = isAttachment ? 3 : null
        };
    }
}

public sealed class FormBuilderChoiceRow
{
    public string Code { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

public sealed record FormBuilderRegexPreset(
    string Id,
    string Label,
    string Pattern,
    string DefaultMessage,
    string Example);

public sealed record FormBuilderSectionMeta
{
    public string Name { get; set; } = string.Empty;

    public bool Collapsible { get; set; } = true;

    public bool CollapsedByDefault { get; set; }

    public string VisibilityDependsOn { get; set; } = string.Empty;

    public string VisibilityOperator { get; set; } = "equals";

    public string VisibilityValue { get; set; } = string.Empty;
}

public sealed record FormBuilderXlsSurveyRow(
    string Type,
    string Name,
    string Label,
    string Hint,
    string Required,
    string Relevant,
    string Appearance);

public sealed record FormBuilderXlsChoiceRow(
    string ListName,
    string Name,
    string Label);

public sealed record FormBuilderPreviewValidationIssue(
    string FieldId,
    string Label,
    string Message,
    bool IsWarning = false);

public sealed record FormBuilderDynamicDefaultToken(
    string Token,
    string Label,
    string PreviewSample);

public static class FormBuilderDesignerCatalog
{
    public static IReadOnlyList<string> Categories { get; } =
    [
        "Basic",
        "Choices",
        "Field Capture",
        "Structure"
    ];

    public static IReadOnlyList<FormBuilderFieldPreset> Presets { get; } =
    [
        // Basic
        new("text", "Text", "Single-line text", "Basic", "text", "text", "text", "text_field", "Text field"),
        new("longtext", "Long Text", "Multi-line notes", "Basic", "multiline", "text", "multiline", "notes", "Notes"),
        new("number", "Number", "Whole integer", "Basic", "number", "number", "number", "count", "Count"),
        new("decimal", "Decimal", "Measurement / float", "Basic", "decimal", "number", "decimal", "measurement", "Measurement"),
        new("date", "Date", "Calendar date", "Basic", "date", "date", "date", "inspection_date", "Inspection date"),
        new("datetime", "Date & Time", "Timestamp capture", "Basic", "datetime", "date", "datetime", "recorded_at", "Recorded at"),
        new("toggle", "Yes / No", "Boolean switch", "Basic", "toggle", "choice", "toggle", "verified", "Verified", "coded", "yes=Yes\nno=No"),

        // Choices
        new("single-choice", "Single Choice", "Dropdown or radio", "Choices", "select", "choice", "dropdown", "status", "Status", "coded", "good=Good\nfair=Fair\npoor=Poor"),
        new("multi-choice", "Multiple Choice", "Checkboxes", "Choices", "checkboxes", "choice", "checkboxes", "defects", "Observed defects", "coded", "corrosion=Corrosion\nleak=Leak\nobstructed=Obstructed"),

        // Field Capture (GIS)
        new("photo", "Photo / Media", "Camera or file", "Field Capture", "photo", "attachment", "photo", "site_photo", "Site photo", DefaultHint: "Capture a clear photo of the asset"),
        new("signature", "Signature", "Sign-off capture", "Field Capture", "signature", "attachment", "signature", "inspector_signature", "Inspector signature", DefaultHint: "Sign to confirm field inspection"),
        new("barcode", "Barcode / QR", "Asset tag scan", "Field Capture", "barcode", "text", "barcode", "asset_tag", "Asset barcode", DefaultHint: "Scan QR or barcode on equipment"),
        new("gps", "GPS Location", "Point / geometry", "Field Capture", "gps", "geometry", "gps", "location", "GPS location", DefaultHint: "Capture current GNSS position"),

        // Structure
        new("section", "Section / Group", "Collapsible block", "Structure", "section", "section", "section", "section", "New section"),
        new("calculated", "Calculated", "Read-only output", "Structure", "calculated", "text", "calculated", "calculated_value", "Calculated value", DefaultReadOnly: true, DefaultHint: "Automatically derived value"),
        new("info", "Info Banner", "Guidance note", "Structure", "info", "text", "info", "guidance_note", "Field instructions", DefaultReadOnly: true, DefaultHint: "Follow safety protocol before inspecting.")
    ];

    public static IReadOnlyList<FormBuilderRegexPreset> RegexPresets { get; } =
    [
        new("email", "Email address", @"^[^@\s]+@[^@\s]+\.[^@\s]+$", "Enter a valid email address.", "inspector@agency.gov"),
        new("phone", "Phone number", @"^\+?[0-9\s\-\(\)]{7,20}$", "Enter a valid phone number.", "(555) 234-5678"),
        new("parcel", "Parcel / Asset ID", @"^[A-Z0-9]{2,6}-[A-Z0-9]{2,8}$", "Use uppercase code format like HYD-0421.", "HYD-0421"),
        new("postal", "US ZIP / Postal code", @"^[0-9]{5}(?:-[0-9]{4})?$", "Enter a 5-digit or ZIP+4 postal code.", "96813"),
        new("url", "Web URL", @"^https?://[^\s/$.?#].[^\s]*$", "Enter a URL starting with http:// or https://.", "https://honua.io"),
        new("custom", "Custom regex", string.Empty, "Value does not match the required pattern.", "^[A-Z]+$")
    ];

    public static IReadOnlyList<(string Value, string Label)> VisibilityOperatorOptions { get; } =
    [
        ("equals", "equals"),
        ("notEquals", "does not equal"),
        ("contains", "contains"),
        ("isNotEmpty", "is filled"),
        ("isEmpty", "is empty"),
        ("gt", "is greater than (>)"),
        ("gte", "is at least (>=)"),
        ("lt", "is less than (<)"),
        ("lte", "is at most (<=)"),
        ("in", "is one of (comma list)")
    ];

    public static IReadOnlyList<FormBuilderDynamicDefaultToken> DynamicDefaultTokens { get; } =
    [
        new("@now", "Current timestamp", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture)),
        new("@today", "Today's date", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        new("@current_user", "Signed-in worker", "field.inspector@honua.io"),
        new("@gps_coords", "GPS coordinates", "21.3069, -157.8583"),
        new("@gps_accuracy", "GPS accuracy (m)", "3.2"),
        new("@uuid", "Unique ID", "a4f9c2e1-7b30-4c9a-9f12-08d2e1b4c9a0")
    ];

    public static string ResolveDefaultForPreview(string? rawDefault)
    {
        if (string.IsNullOrWhiteSpace(rawDefault))
        {
            return string.Empty;
        }

        var trimmed = rawDefault.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "@now" or "now()" => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            "@today" => DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "@current_user" or "@mm_username" => "field.inspector@honua.io",
            "@gps_coords" => "21.3069, -157.8583",
            "@gps_accuracy" => "3.2",
            "@uuid" => "a4f9c2e1-7b30-4c9a-9f12-08d2e1b4c9a0",
            _ => trimmed
        };
    }

    public static string FormatPhotoFilenamePreview(string? pattern, string fieldId)
    {
        var template = string.IsNullOrWhiteSpace(pattern)
            ? "{field_id}_{@today}"
            : pattern.Trim();
        var sample = template
            .Replace("{field_id}", string.IsNullOrWhiteSpace(fieldId) ? "photo" : fieldId.Trim(), StringComparison.OrdinalIgnoreCase)
            .Replace("{asset_id}", "HYD-0421", StringComparison.OrdinalIgnoreCase)
            .Replace("{@now}", "20261202_0915", StringComparison.OrdinalIgnoreCase)
            .Replace("{@today}", "20261202", StringComparison.OrdinalIgnoreCase)
            .Replace("{@current_user}", "inspector", StringComparison.OrdinalIgnoreCase);
        return sample.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? sample : $"{sample}.jpg";
    }

    public static string GenerateUniqueFieldId(string prefix, IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var baseId = SanitizeSlug(prefix, "field");
        var used = new HashSet<string>(
            existingFields
                .Select(f => f.FieldId?.Trim())
                .Where(id => !string.IsNullOrEmpty(id))!,
            StringComparer.OrdinalIgnoreCase);

        if (!used.Contains(baseId))
        {
            return baseId;
        }

        for (var suffix = 2; suffix < 1000; suffix++)
        {
            var candidate = $"{baseId}_{suffix.ToString(CultureInfo.InvariantCulture)}";
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }

        return $"{baseId}_{Guid.NewGuid().ToString("N")[..6]}";
    }

    public static string GenerateUniqueSectionName(string baseName, IReadOnlyList<string> existingSections)
    {
        var trimmed = string.IsNullOrWhiteSpace(baseName) ? "Section" : baseName.Trim();
        var used = new HashSet<string>(existingSections, StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(trimmed))
        {
            return trimmed;
        }

        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{trimmed} {i.ToString(CultureInfo.InvariantCulture)}";
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }

        return $"{trimmed} {existingSections.Count + 1}";
    }

    public static string ResolveEffectiveAppearance(StudioFormFieldEditor field)
    {
        if (!string.IsNullOrWhiteSpace(field.Appearance))
        {
            return field.Appearance.Trim().ToLowerInvariant();
        }

        var type = (field.Type ?? "text").Trim().ToLowerInvariant();
        if (field.IsAttachment)
        {
            return field.FieldId.Contains("sign", StringComparison.OrdinalIgnoreCase)
                || field.Label.Contains("sign", StringComparison.OrdinalIgnoreCase)
                ? "signature"
                : "photo";
        }

        if (type == "geometry")
        {
            return "gps";
        }

        if (type == "date")
        {
            return "date";
        }

        if (type == "number")
        {
            return "number";
        }

        if (type == "choice" || string.Equals(field.DomainKind, "coded", StringComparison.OrdinalIgnoreCase))
        {
            var choices = ParseChoiceRows(field.Choices);
            if (choices.Count == 2 && LooksBoolean(choices))
            {
                return "toggle";
            }

            return choices.Count > 0 && choices.Count <= 4 ? "radio" : "dropdown";
        }

        if (field.ReadOnly && !string.IsNullOrWhiteSpace(field.Hint))
        {
            return "calculated";
        }

        if (field.FieldId.Contains("note", StringComparison.OrdinalIgnoreCase)
            || field.FieldId.Contains("comment", StringComparison.OrdinalIgnoreCase)
            || field.FieldId.Contains("desc", StringComparison.OrdinalIgnoreCase))
        {
            return "multiline";
        }

        if (field.FieldId.Contains("barcode", StringComparison.OrdinalIgnoreCase)
            || field.FieldId.Contains("qr", StringComparison.OrdinalIgnoreCase))
        {
            return "barcode";
        }

        return "text";
    }

    public static string DisplayTypeLabel(StudioFormFieldEditor field) =>
        ResolveEffectiveAppearance(field) switch
        {
            "multiline" => "Long Text",
            "number" => "Number",
            "decimal" => "Decimal",
            "date" => "Date",
            "datetime" => "Date & Time",
            "toggle" => "Yes / No",
            "dropdown" => "Dropdown",
            "radio" => "Radio Choice",
            "checkboxes" => "Multi-Choice",
            "photo" => "Photo / Media",
            "signature" => "Signature",
            "barcode" => "Barcode / QR",
            "gps" => "GPS Location",
            "calculated" => "Calculated",
            "info" => "Info Banner",
            _ => "Text"
        };

    public static List<FormBuilderChoiceRow> ParseChoiceRows(string? raw)
    {
        var rows = new List<FormBuilderChoiceRow>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return rows;
        }

        foreach (var line in raw.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var eq = trimmed.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && eq < trimmed.Length - 1)
            {
                rows.Add(new FormBuilderChoiceRow
                {
                    Code = trimmed[..eq].Trim(),
                    Label = trimmed[(eq + 1)..].Trim()
                });
            }
            else if (eq > 0)
            {
                var code = trimmed[..eq].Trim();
                rows.Add(new FormBuilderChoiceRow { Code = code, Label = code });
            }
            else
            {
                rows.Add(new FormBuilderChoiceRow { Code = trimmed, Label = trimmed });
            }
        }

        return rows;
    }

    public static string SerializeChoiceRows(IEnumerable<FormBuilderChoiceRow> rows)
    {
        var lines = new List<string>();
        foreach (var row in rows)
        {
            var code = (row.Code ?? string.Empty).Trim();
            var label = (row.Label ?? string.Empty).Trim();
            if (code.Length == 0 && label.Length == 0)
            {
                continue;
            }

            if (code.Length == 0)
            {
                code = SanitizeSlug(label, "option");
            }

            lines.Add(label.Length == 0 || string.Equals(code, label, StringComparison.Ordinal)
                ? code
                : $"{code}={label}");
        }

        return string.Join('\n', lines);
    }

    public static bool LooksBoolean(IReadOnlyList<FormBuilderChoiceRow> choices)
    {
        if (choices.Count != 2)
        {
            return false;
        }

        var codes = choices.Select(c => c.Code.Trim().ToLowerInvariant()).ToHashSet();
        return codes.SetEquals(["true", "false"])
            || codes.SetEquals(["yes", "no"])
            || codes.SetEquals(["y", "n"])
            || codes.SetEquals(["0", "1"]);
    }

    public static StudioFormFieldEditor CloneField(
        StudioFormFieldEditor source,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var newId = GenerateUniqueFieldId($"{source.FieldId}_copy", existingFields);
        return new StudioFormFieldEditor
        {
            FieldId = newId,
            Label = string.IsNullOrWhiteSpace(source.Label) ? "Copy" : $"{source.Label} (copy)",
            Group = source.Group,
            OriginalSectionId = source.OriginalSectionId,
            Type = source.Type,
            TargetField = source.IsAttachment ? string.Empty : newId,
            Required = source.Required,
            ReadOnly = source.ReadOnly,
            Hidden = source.Hidden,
            Private = source.Private,
            Hint = source.Hint,
            Placeholder = source.Placeholder,
            DefaultValue = source.DefaultValue,
            Appearance = source.Appearance,
            DomainKind = source.DomainKind,
            Choices = source.Choices,
            RangeMin = source.RangeMin,
            RangeMax = source.RangeMax,
            ValidationType = source.ValidationType,
            ValidationValue = source.ValidationValue,
            ValidationMessage = source.ValidationMessage,
            VisibilityDependsOn = source.VisibilityDependsOn,
            VisibilityOperator = source.VisibilityOperator,
            VisibilityValue = source.VisibilityValue,
            AttachmentMaxCount = source.AttachmentMaxCount
        };
    }

    public static StudioFormFieldEditor FromLayerField(
        ConsoleLayerField column,
        string? sectionName,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var fieldId = GenerateUniqueFieldId(column.Name, existingFields);
        var (wireType, appearance) = MapLayerColumnType(column);
        var field = new StudioFormFieldEditor
        {
            FieldId = fieldId,
            Label = !string.IsNullOrWhiteSpace(column.Alias) ? column.Alias : HumanizeColumnName(column.Name),
            Group = sectionName ?? string.Empty,
            Type = wireType,
            Appearance = appearance,
            TargetField = column.Name,
            DefaultValue = column.DefaultValueText ?? string.Empty
        };

        ApplyLayerDomain(field, column);
        return field;
    }

    public static void ApplyLayerDomain(StudioFormFieldEditor field, ConsoleLayerField column)
    {
        if (column.DomainKind == ConsoleDomainKind.CodedValue && column.CodedValues.Count > 0)
        {
            field.Type = "choice";
            field.DomainKind = "coded";
            field.Choices = string.Join(
                '\n',
                column.CodedValues.Select(v =>
                    string.IsNullOrWhiteSpace(v.Label) || string.Equals(v.Code, v.Label, StringComparison.Ordinal)
                        ? v.Code
                        : $"{v.Code}={v.Label}"));
            if (string.IsNullOrWhiteSpace(field.Appearance) || field.Appearance == "text")
            {
                field.Appearance = column.CodedValues.Count <= 4 ? "radio" : "dropdown";
            }
        }
        else if (column.DomainKind == ConsoleDomainKind.Range
            && (column.RangeMin is not null || column.RangeMax is not null))
        {
            field.DomainKind = "range";
            field.RangeMin = column.RangeMin?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            field.RangeMax = column.RangeMax?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    public static (string WireType, string Appearance) MapLayerColumnType(ConsoleLayerField column)
    {
        if (column.DomainKind == ConsoleDomainKind.CodedValue && column.CodedValues.Count > 0)
        {
            return ("choice", column.CodedValues.Count <= 4 ? "radio" : "dropdown");
        }

        var normalized = (column.Type ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized.Contains("geom", StringComparison.Ordinal) || normalized.Contains("point", StringComparison.Ordinal))
        {
            return ("geometry", "gps");
        }

        if (normalized.Contains("timestamp", StringComparison.Ordinal) || normalized.Contains("datetime", StringComparison.Ordinal))
        {
            return ("date", "datetime");
        }

        if (normalized.Contains("date", StringComparison.Ordinal))
        {
            return ("date", "date");
        }

        if (normalized.Contains("double", StringComparison.Ordinal)
            || normalized.Contains("float", StringComparison.Ordinal)
            || normalized.Contains("single", StringComparison.Ordinal)
            || normalized.Contains("numeric", StringComparison.Ordinal)
            || normalized.Contains("decimal", StringComparison.Ordinal))
        {
            return ("number", "decimal");
        }

        if (normalized.Contains("int", StringComparison.Ordinal)
            || normalized.Contains("small", StringComparison.Ordinal)
            || normalized.Contains("oid", StringComparison.Ordinal)
            || normalized.Contains("number", StringComparison.Ordinal))
        {
            return ("number", "number");
        }

        if (normalized.Contains("bool", StringComparison.Ordinal))
        {
            return ("choice", "toggle");
        }

        return ("text", "text");
    }

    public static string ShortLayerTypeLabel(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return "Text";
        }

        var cleaned = rawType.Replace("esriFieldType", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return cleaned switch
        {
            "String" or "varchar" or "text" => "Text",
            "Integer" or "SmallInteger" or "BigInteger" or "int4" or "int8" => "Integer",
            "Double" or "Single" or "float8" or "numeric" => "Decimal",
            "Date" or "DateOnly" => "Date",
            "TimestampOffset" or "timestamptz" or "DateTime" => "DateTime",
            "Geometry" => "Geometry",
            "OID" => "OID",
            "GlobalID" or "GUID" => "GUID",
            _ => cleaned
        };
    }

    public static List<StudioFormFieldEditor> CreateInspectionTemplateFields() =>
    [
        new StudioFormFieldEditor
        {
            FieldId = "asset_id",
            Label = "Asset ID",
            Group = "Identification",
            Type = "text",
            Appearance = "barcode",
            TargetField = "asset_id",
            Required = true,
            Placeholder = "e.g. HYD-0421",
            Hint = "Scan barcode or enter the asset identifier"
        },
        new StudioFormFieldEditor
        {
            FieldId = "inspection_date",
            Label = "Inspection date",
            Group = "Identification",
            Type = "date",
            Appearance = "date",
            TargetField = "inspection_date",
            Required = true
        },
        new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Asset condition",
            Group = "Inspection",
            Type = "choice",
            Appearance = "radio",
            TargetField = "condition",
            Required = true,
            DomainKind = "coded",
            Choices = "good=Good\nneeds-repair=Needs repair\ncritical=Critical"
        },
        new StudioFormFieldEditor
        {
            FieldId = "repair_notes",
            Label = "Repair details",
            Group = "Inspection",
            Type = "text",
            Appearance = "multiline",
            TargetField = "repair_notes",
            Placeholder = "Describe damage, hazards, or parts needed...",
            VisibilityDependsOn = "condition",
            VisibilityOperator = "notEquals",
            VisibilityValue = "good"
        },
        new StudioFormFieldEditor
        {
            FieldId = "site_photo",
            Label = "Site photo",
            Group = "Evidence",
            Type = "attachment",
            Appearance = "photo",
            AttachmentMaxCount = 4,
            Hint = "Attach up to 4 field photos showing current state"
        }
    ];

    public static string SanitizeSlug(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var builder = new StringBuilder(raw.Length);
        var lastWasSeparator = false;
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
                lastWasSeparator = false;
            }
            else if (!lastWasSeparator && builder.Length > 0)
            {
                builder.Append('_');
                lastWasSeparator = true;
            }
        }

        var result = builder.ToString().Trim('_');
        return string.IsNullOrEmpty(result) ? fallback : result;
    }

    public static string HumanizeColumnName(string columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            return "Field";
        }

        var words = columnName
            .Replace('_', ' ')
            .Replace('-', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return columnName;
        }

        return string.Join(' ', words.Select((w, i) =>
            i == 0
                ? char.ToUpperInvariant(w[0]) + w[1..]
                : w));
    }
}

public static class FormBuilderLogicEvaluator
{
    public static bool IsFieldVisible(
        StudioFormFieldEditor field,
        IReadOnlyDictionary<string, string> values)
    {
        if (field.Hidden)
        {
            return false;
        }

        var dependsOn = field.VisibilityDependsOn?.Trim();
        if (string.IsNullOrEmpty(dependsOn))
        {
            return true;
        }

        values.TryGetValue(dependsOn, out var rawActual);
        var actual = rawActual?.Trim() ?? string.Empty;
        var expected = field.VisibilityValue?.Trim() ?? string.Empty;
        var op = string.IsNullOrWhiteSpace(field.VisibilityOperator)
            ? "equals"
            : field.VisibilityOperator.Trim();

        return op.ToLowerInvariant() switch
        {
            "equals" or "eq" or "==" => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "notequals" or "neq" or "!=" => !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "contains" => !string.IsNullOrEmpty(expected)
                && actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            "isempty" => string.IsNullOrEmpty(actual),
            "isnotempty" => !string.IsNullOrEmpty(actual),
            "gt" or "greaterthan" => CompareNumeric(actual, expected, static (a, b) => a > b),
            "gte" => CompareNumeric(actual, expected, static (a, b) => a >= b),
            "lt" or "lessthan" => CompareNumeric(actual, expected, static (a, b) => a < b),
            "lte" => CompareNumeric(actual, expected, static (a, b) => a <= b),
            "in" => MatchesList(actual, expected),
            _ => true
        };
    }

    public static string FormatRuleSummary(
        string? dependsOn,
        string? op,
        string? value,
        IReadOnlyList<StudioFormFieldEditor> fields)
    {
        if (string.IsNullOrWhiteSpace(dependsOn))
        {
            return string.Empty;
        }

        var targetField = fields.FirstOrDefault(f =>
            string.Equals(f.FieldId?.Trim(), dependsOn.Trim(), StringComparison.OrdinalIgnoreCase));
        var targetLabel = targetField is not null && !string.IsNullOrWhiteSpace(targetField.Label)
            ? targetField.Label
            : dependsOn.Trim();

        var normalizedOp = (op ?? "equals").Trim().ToLowerInvariant();
        return normalizedOp switch
        {
            "isempty" => $"If {targetLabel} is empty",
            "isnotempty" => $"If {targetLabel} is filled",
            "notequals" => $"If {targetLabel} != \"{value}\"",
            "contains" => $"If {targetLabel} contains \"{value}\"",
            "gt" => $"If {targetLabel} > {value}",
            "gte" => $"If {targetLabel} >= {value}",
            "lt" => $"If {targetLabel} < {value}",
            "lte" => $"If {targetLabel} <= {value}",
            "in" => $"If {targetLabel} in [{value}]",
            _ => $"If {targetLabel} = \"{value}\""
        };
    }

    public static IReadOnlyList<FormBuilderPreviewValidationIssue> ValidatePreviewSubmission(
        IReadOnlyList<StudioFormFieldEditor> fields,
        IReadOnlyDictionary<string, string> values)
    {
        var issues = new List<FormBuilderPreviewValidationIssue>();

        foreach (var field in fields)
        {
            if (!IsFieldVisible(field, values))
            {
                continue;
            }

            var key = string.IsNullOrWhiteSpace(field.FieldId) ? field.Label : field.FieldId.Trim();
            var label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label;
            values.TryGetValue(key, out var raw);
            var val = raw?.Trim() ?? string.Empty;

            var isSoft = string.Equals(field.ConstraintEnforcement, "soft", StringComparison.OrdinalIgnoreCase);

            if (field.Required && string.IsNullOrEmpty(val))
            {
                issues.Add(new FormBuilderPreviewValidationIssue(key, label, $"{label} is required.", isSoft));
                continue;
            }

            if (string.IsNullOrEmpty(val))
            {
                continue;
            }

            // Domain numeric range check
            if (string.Equals(field.DomainKind, "range", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var numVal))
            {
                if (double.TryParse(field.RangeMin, NumberStyles.Float, CultureInfo.InvariantCulture, out var min)
                    && numVal < min)
                {
                    issues.Add(new FormBuilderPreviewValidationIssue(key, label, $"{label} must be at least {field.RangeMin}.", isSoft));
                }

                if (double.TryParse(field.RangeMax, NumberStyles.Float, CultureInfo.InvariantCulture, out var max)
                    && numVal > max)
                {
                    issues.Add(new FormBuilderPreviewValidationIssue(key, label, $"{label} must be at most {field.RangeMax}.", isSoft));
                }
            }

            // Declarative validation rule check
            var ruleType = field.ValidationType?.Trim() ?? "none";
            if (!string.Equals(ruleType, "none", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(field.ValidationValue))
            {
                var customMsg = string.IsNullOrWhiteSpace(field.ValidationMessage)
                    ? null
                    : field.ValidationMessage.Trim();

                switch (ruleType)
                {
                    case "minLength" when int.TryParse(field.ValidationValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minLen) && val.Length < minLen:
                        issues.Add(new FormBuilderPreviewValidationIssue(key, label, customMsg ?? $"{label} must be at least {minLen} characters.", isSoft));
                        break;
                    case "maxLength" when int.TryParse(field.ValidationValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxLen) && val.Length > maxLen:
                        issues.Add(new FormBuilderPreviewValidationIssue(key, label, customMsg ?? $"{label} must be at most {maxLen} characters.", isSoft));
                        break;
                    case "min" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var vMin)
                        && double.TryParse(field.ValidationValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var tMin)
                        && vMin < tMin:
                        issues.Add(new FormBuilderPreviewValidationIssue(key, label, customMsg ?? $"{label} must be >= {field.ValidationValue}.", isSoft));
                        break;
                    case "max" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var vMax)
                        && double.TryParse(field.ValidationValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var tMax)
                        && vMax > tMax:
                        issues.Add(new FormBuilderPreviewValidationIssue(key, label, customMsg ?? $"{label} must be <= {field.ValidationValue}.", isSoft));
                        break;
                    case "regex":
                        try
                        {
                            if (!Regex.IsMatch(val, field.ValidationValue, RegexOptions.None, TimeSpan.FromMilliseconds(150)))
                            {
                                issues.Add(new FormBuilderPreviewValidationIssue(key, label, customMsg ?? $"{label} does not match the required pattern.", isSoft));
                            }
                        }
                        catch (ArgumentException)
                        {
                            // Ignore invalid author regex during live preview typing
                        }
                        break;
                }
            }
        }

        return issues;
    }

    private static bool CompareNumeric(string actual, string expected, Func<double, double, bool> compare) =>
        double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
        && double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
        && compare(a, b);

    private static bool MatchesList(string actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        var cleaned = expected.Trim().TrimStart('[').TrimEnd(']');
        var parts = cleaned.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('"', '\''));
        return parts.Any(p => string.Equals(p, actual, StringComparison.OrdinalIgnoreCase));
    }
}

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
            var group = (field.Group ?? string.Empty).Trim();
            if (!string.Equals(group, openGroup ?? string.Empty, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(openGroup))
                {
                    survey.Add(new FormBuilderXlsSurveyRow("end_group", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
                }

                if (!string.IsNullOrEmpty(group))
                {
                    var groupSlug = FormBuilderDesignerCatalog.SanitizeSlug(group, "group");
                    survey.Add(new FormBuilderXlsSurveyRow("begin_group", groupSlug, group, string.Empty, string.Empty, string.Empty, "field-list"));
                }

                openGroup = string.IsNullOrEmpty(group) ? null : group;
            }

            var appearance = FormBuilderDesignerCatalog.ResolveEffectiveAppearance(field);
            var listName = $"{FormBuilderDesignerCatalog.SanitizeSlug(field.FieldId, "choices")}_list";
            var parsedChoices = FormBuilderDesignerCatalog.ParseChoiceRows(field.Choices);
            var xlsType = MapXlsType(field, appearance, listName, parsedChoices.Count > 0);
            if (xlsType.StartsWith("select_", StringComparison.Ordinal))
            {
                foreach (var choice in parsedChoices)
                {
                    choices.Add(new FormBuilderXlsChoiceRow(listName, choice.Code, choice.Label));
                }
            }

            var relevant = BuildXlsRelevant(field);
            var xlsAppearance = appearance switch
            {
                "multiline" => "multiline",
                "dropdown" => "minimal",
                "radio" => "horizontal-compact",
                "signature" => "signature",
                "info" => "note",
                _ => string.Empty
            };

            survey.Add(new FormBuilderXlsSurveyRow(
                xlsType,
                string.IsNullOrWhiteSpace(field.FieldId) ? "unnamed" : field.FieldId.Trim(),
                string.IsNullOrWhiteSpace(field.Label) ? field.FieldId : field.Label,
                field.Hint,
                field.Required ? "yes" : string.Empty,
                relevant,
                xlsAppearance));
        }

        if (!string.IsNullOrEmpty(openGroup))
        {
            survey.Add(new FormBuilderXlsSurveyRow("end_group", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
        }

        return (survey, choices);
    }

    private static string MapXlsType(StudioFormFieldEditor field, string appearance, string listName, bool hasChoices) =>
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
            "checkboxes" when hasChoices => $"select_multiple {listName}",
            "dropdown" or "radio" or "toggle" when hasChoices => $"select_one {listName}",
            _ => field.Type switch
            {
                "number" => "decimal",
                "date" => "date",
                "geometry" => "geopoint",
                "attachment" => "image",
                "choice" when hasChoices => $"select_one {listName}",
                _ => "text"
            }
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
