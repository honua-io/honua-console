using System.Globalization;
using System.Text;

namespace Honua.Console.Shell.Models;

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
        new() { Id = "text", Label = "Text", Subtitle = "Single-line text", Category = "Basic", IconKey = "text", WireType = "text", Appearance = "text", DefaultFieldPrefix = "text_field", DefaultLabel = "Text field" },
        new() { Id = "longtext", Label = "Long Text", Subtitle = "Multi-line notes", Category = "Basic", IconKey = "multiline", WireType = "text", Appearance = "multiline", DefaultFieldPrefix = "notes", DefaultLabel = "Notes" },
        new() { Id = "number", Label = "Number", Subtitle = "Whole number", Category = "Basic", IconKey = "number", WireType = "integer", Appearance = "number", DefaultFieldPrefix = "count", DefaultLabel = "Count" },
        new() { Id = "decimal", Label = "Decimal", Subtitle = "Measurement / float", Category = "Basic", IconKey = "decimal", WireType = "number", Appearance = "decimal", DefaultFieldPrefix = "measurement", DefaultLabel = "Measurement" },
        new() { Id = "date", Label = "Date", Subtitle = "Calendar date", Category = "Basic", IconKey = "date", WireType = "date", Appearance = "date", DefaultFieldPrefix = "inspection_date", DefaultLabel = "Inspection date" },
        new() { Id = "datetime", Label = "Date & Time", Subtitle = "Timestamp capture", Category = "Basic", IconKey = "datetime", WireType = "datetime", Appearance = "datetime", DefaultFieldPrefix = "recorded_at", DefaultLabel = "Recorded at" },
        new() { Id = "toggle", Label = "Yes / No", Subtitle = "Boolean switch", Category = "Basic", IconKey = "toggle", WireType = "boolean", Appearance = "toggle", DefaultFieldPrefix = "verified", DefaultLabel = "Verified" },
        new() { Id = "single-choice", Label = "Single Choice", Subtitle = "Dropdown or radio", Category = "Choices", IconKey = "select", WireType = "choice", Appearance = "dropdown", DefaultFieldPrefix = "status", DefaultLabel = "Status", DefaultDomainKind = "coded", DefaultChoices = "good=Good\nfair=Fair\npoor=Poor" },
        new() { Id = "multi-choice", Label = "Multiple Choice", Subtitle = "Checkboxes", Category = "Choices", IconKey = "checkboxes", WireType = "choice", Appearance = "checkboxes", DefaultFieldPrefix = "defects", DefaultLabel = "Observed defects", DefaultDomainKind = "coded", DefaultChoices = "corrosion=Corrosion\nleak=Leak\nobstructed=Obstructed" },
        new() { Id = "photo", Label = "Photo / Media", Subtitle = "Camera or file", Category = "Field Capture", IconKey = "photo", WireType = "attachment", Appearance = "photo", DefaultFieldPrefix = "site_photo", DefaultLabel = "Site photo", DefaultHint = "Capture a clear photo of the asset" },
        new() { Id = "signature", Label = "Signature", Subtitle = "Sign-off capture", Category = "Field Capture", IconKey = "signature", WireType = "attachment", Appearance = "signature", DefaultFieldPrefix = "inspector_signature", DefaultLabel = "Inspector signature", DefaultHint = "Sign to confirm field inspection" },
        new() { Id = "barcode", Label = "Barcode / QR", Subtitle = "Asset tag scan", Category = "Field Capture", IconKey = "barcode", WireType = "text", Appearance = "barcode", DefaultFieldPrefix = "asset_tag", DefaultLabel = "Asset barcode", DefaultHint = "Scan QR or barcode on equipment" },
        new() { Id = "gps", Label = "GPS Location", Subtitle = "Point / geometry", Category = "Field Capture", IconKey = "gps", WireType = "geometry", Appearance = "gps", DefaultFieldPrefix = "location", DefaultLabel = "GPS location", DefaultHint = "Capture current GNSS position" },
        new() { Id = "section", Label = "Section / Group", Subtitle = "Collapsible block", Category = "Structure", IconKey = "section", WireType = "section", Appearance = "section", DefaultFieldPrefix = "section", DefaultLabel = "New section" },
        new() { Id = "calculated", Label = "Calculated", Subtitle = "Read-only output", Category = "Structure", IconKey = "calculated", WireType = "text", Appearance = "calculated", DefaultFieldPrefix = "calculated_value", DefaultLabel = "Calculated value", DefaultReadOnly = true, DefaultHint = "Automatically derived value" },
        new() { Id = "info", Label = "Info Banner", Subtitle = "Guidance note", Category = "Structure", IconKey = "info", WireType = "text", Appearance = "info", DefaultFieldPrefix = "guidance_note", DefaultLabel = "Field instructions", DefaultReadOnly = true, DefaultHint = "Follow safety protocol before inspecting." }
    ];

    public static IReadOnlyList<FormBuilderRegexPreset> RegexPresets { get; } =
    [
        new() { Id = "email", Label = "Email address", Pattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$", DefaultMessage = "Enter a valid email address.", Example = "inspector@agency.gov" },
        new() { Id = "phone", Label = "Phone number", Pattern = @"^\+?[0-9\s\-\(\)]{7,20}$", DefaultMessage = "Enter a valid phone number.", Example = "(555) 234-5678" },
        new() { Id = "parcel", Label = "Parcel / Asset ID", Pattern = @"^[A-Z0-9]{2,6}-[A-Z0-9]{2,8}$", DefaultMessage = "Use uppercase code format like HYD-0421.", Example = "HYD-0421" },
        new() { Id = "postal", Label = "US ZIP / Postal code", Pattern = @"^[0-9]{5}(?:-[0-9]{4})?$", DefaultMessage = "Enter a 5-digit or ZIP+4 postal code.", Example = "96813" },
        new() { Id = "url", Label = "Web URL", Pattern = @"^https?://[^\s/$.?#].[^\s]*$", DefaultMessage = "Enter a URL starting with http:// or https://.", Example = "https://honua.io" },
        new() { Id = "custom", Label = "Custom regex", Pattern = string.Empty, DefaultMessage = "Value does not match the required pattern.", Example = "^[A-Z]+$" }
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

    public static IReadOnlyList<FormBuilderDynamicDefaultToken> DynamicDefaultTokensFor(string? fieldType) =>
        StudioFormFieldTypes.ValueKindOf(fieldType) switch
        {
            StudioFormValueKind.Integer or StudioFormValueKind.Boolean or StudioFormValueKind.Json => [],
            StudioFormValueKind.Number => DynamicDefaultTokens.Where(token => token.Token == "@gps_accuracy").ToArray(),
            StudioFormValueKind.Uuid => DynamicDefaultTokens.Where(token => token.Token == "@uuid").ToArray(),
            _ => DynamicDefaultTokens
        };

    public static bool IsDefaultToken(string? fieldType, string text) =>
        DynamicDefaultTokensFor(fieldType).Any(token => string.Equals(token.Token, text.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string ResolveDefaultForPreview(string? rawDefault)
    {
        if (string.IsNullOrWhiteSpace(rawDefault))
        {
            return string.Empty;
        }

        return rawDefault.Trim().ToLowerInvariant() switch
        {
            "@now" or "now()" => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            "@today" => DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "@current_user" or "@mm_username" => "field.inspector@honua.io",
            "@gps_coords" => "21.3069, -157.8583",
            "@gps_accuracy" => "3.2",
            "@uuid" => "a4f9c2e1-7b30-4c9a-9f12-08d2e1b4c9a0",
            _ => rawDefault.Trim()
        };
    }

    public static string FormatPhotoFilenamePreview(string? pattern, string fieldId)
    {
        var template = string.IsNullOrWhiteSpace(pattern) ? "{field_id}_{@today}" : pattern.Trim();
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
        var used = existingFields
            .Select(f => f.FieldId?.Trim())
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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
        var chosen = (field.Appearance ?? string.Empty).Trim().ToLowerInvariant();
        if (chosen.Length > 0 && (!StudioFormFieldTypes.HasChoiceControlWhenCoded(field.Type) || AppearanceOptionsFor(field).Any(option => option.Value == chosen)))
        {
            return chosen;
        }

        if (field.IsAttachment)
        {
            return IsSignatureName(field) ? "signature" : "photo";
        }

        var type = (field.Type ?? "text").Trim().ToLowerInvariant();
        return type switch
        {
            "geometry" => "gps",
            "choice" => InferChoiceAppearance(field),
            _ when IsCoded(field) => InferChoiceAppearance(field),
            "date" => "date",
            "datetime" => "datetime",
            _ when StudioFormFieldTypes.IsNumeric(type) => "number",
            _ when StudioFormFieldTypes.IsBoolean(type) => "toggle",
            "uuid" => "uuid",
            "json" => "json",
            _ => InferTextAppearance(field)
        };
    }

    public static IReadOnlyList<(string Value, string Label)> AppearanceOptionsFor(StudioFormFieldEditor field)
    {
        var type = (field.Type ?? "text").Trim().ToLowerInvariant();
        if (StudioFormFieldTypes.HasChoiceControlWhenCoded(field.Type) && IsCoded(field))
        {
            return [("dropdown", "Dropdown menu"), ("radio", "Radio buttons"), ("toggle", "Yes / No switch")];
        }

        return type switch
        {
            "choice" => [("dropdown", "Dropdown menu"), ("radio", "Radio buttons"), ("checkboxes", "Multiple choice (checkboxes)"), ("toggle", "Yes / No switch")],
            "integer" or "int" => [("number", "Whole number")],
            "number" or "decimal" or "double" => [("number", "Number"), ("decimal", "Decimal / measurement")],
            "boolean" or "bool" => [("toggle", "Yes / No switch")],
            "date" => [("date", "Calendar date"), ("datetime", "Date & time")],
            "datetime" => [("datetime", "Date & time")],
            "uuid" or "guid" => [("uuid", "Unique ID")],
            "json" => [("json", "JSON text")],
            "attachment" => [("photo", "Photo / media"), ("signature", "Signature pad")],
            "geometry" => [("gps", "GPS location point")],
            _ => [("text", "Single-line text"), ("multiline", "Long text / notes"), ("barcode", "Barcode / QR scan"), ("calculated", "Calculated (read-only)"), ("info", "Info / hint banner")]
        };
    }

    // The values a person can pick for a field; empty for free entry.
    public static IReadOnlyList<FormBuilderChoiceRow> AnswersOf(StudioFormFieldEditor field) =>
        StudioFormFieldTypes.IsBoolean(field.Type) && !IsCoded(field)
            ? [new FormBuilderChoiceRow { Code = "true", Label = "Yes" }, new FormBuilderChoiceRow { Code = "false", Label = "No" }]
            : ParseChoiceRows(field.Choices);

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
            "uuid" => "Unique ID",
            "json" => "JSON",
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
            if (trimmed.Length > 0)
            {
                rows.Add(ParseChoiceLine(trimmed));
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

            code = code.Length == 0 ? SanitizeSlug(label, "option") : code;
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

    // A yes/no list whose labels say nothing more than its codes, so a boolean field can replace it.
    public static bool IsPlainYesNo(IReadOnlyList<FormBuilderChoiceRow> choices) =>
        LooksBoolean(choices)
        && choices.All(choice => choice.Label.Trim().ToLowerInvariant() is "yes" or "no" or "true" or "false" or "y" or "n" or "0" or "1");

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

        var words = columnName.Replace('_', ' ').Replace('-', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0
            ? columnName
            : string.Join(' ', words.Select((w, i) => i == 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));
    }

    private static bool IsCoded(StudioFormFieldEditor field) =>
        string.Equals(field.DomainKind, "coded", StringComparison.OrdinalIgnoreCase);

    private static bool IsSignatureName(StudioFormFieldEditor field) =>
        field.FieldId.Contains("sign", StringComparison.OrdinalIgnoreCase)
        || field.Label.Contains("sign", StringComparison.OrdinalIgnoreCase);

    private static string InferChoiceAppearance(StudioFormFieldEditor field)
    {
        var choices = ParseChoiceRows(field.Choices);
        if (choices.Count == 2 && LooksBoolean(choices))
        {
            return "toggle";
        }

        return choices.Count > 0 && choices.Count <= 4 ? "radio" : "dropdown";
    }

    private static string InferTextAppearance(StudioFormFieldEditor field)
    {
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

    private static FormBuilderChoiceRow ParseChoiceLine(string trimmed)
    {
        var eq = trimmed.IndexOf('=', StringComparison.Ordinal);
        if (eq > 0 && eq < trimmed.Length - 1)
        {
            return new FormBuilderChoiceRow { Code = trimmed[..eq].Trim(), Label = trimmed[(eq + 1)..].Trim() };
        }

        var code = eq > 0 ? trimmed[..eq].Trim() : trimmed;
        return new FormBuilderChoiceRow { Code = code, Label = code };
    }
}
