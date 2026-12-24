namespace Honua.Console.Shell.Models;

public static class FormBuilderLayerMapper
{
    private const string GeoServicesTypePrefix = "esriFieldType";

    private static readonly (string WireType, string Appearance) Text = ("text", "text");
    private static readonly (string WireType, string Appearance) WholeNumber = ("integer", "number");
    private static readonly (string WireType, string Appearance) DecimalNumber = ("number", "decimal");
    private static readonly (string WireType, string Appearance) YesNo = ("boolean", "toggle");
    private static readonly (string WireType, string Appearance) CalendarDate = ("date", "date");
    private static readonly (string WireType, string Appearance) Timestamp = ("datetime", "datetime");
    private static readonly (string WireType, string Appearance) UniqueId = ("uuid", "uuid");
    private static readonly (string WireType, string Appearance) JsonDocument = ("json", "json");

    // The form field type that honua-server accepts for each attribute type. A type that is not listed cannot be
    // filled in by a form: honua-server refuses every form field type for it.
    private static readonly Dictionary<string, (string WireType, string Appearance)> FieldTypeByAttributeType =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["String"] = Text,
            ["text"] = Text,
            ["varchar"] = Text,
            ["Integer"] = WholeNumber,
            ["SmallInteger"] = WholeNumber,
            ["BigInteger"] = WholeNumber,
            ["OID"] = WholeNumber,
            ["int2"] = WholeNumber,
            ["int4"] = WholeNumber,
            ["int8"] = WholeNumber,
            ["Double"] = DecimalNumber,
            ["Float"] = DecimalNumber,
            ["Single"] = DecimalNumber,
            ["Decimal"] = DecimalNumber,
            ["float4"] = DecimalNumber,
            ["float8"] = DecimalNumber,
            ["numeric"] = DecimalNumber,
            ["Boolean"] = YesNo,
            ["bool"] = YesNo,
            ["Date"] = CalendarDate,
            ["DateOnly"] = CalendarDate,
            ["DateTime"] = Timestamp,
            ["TimestampOffset"] = Timestamp,
            ["timestamp"] = Timestamp,
            ["timestamptz"] = Timestamp,
            ["Uuid"] = UniqueId,
            ["GUID"] = UniqueId,
            ["GlobalID"] = UniqueId,
            ["Json"] = JsonDocument,
            ["jsonb"] = JsonDocument
        };

    public static bool CanFillIn(ConsoleLayerField column) => FieldTypeFor(column) is not null;

    // Null for an attribute that no form field can fill in.
    public static StudioFormFieldEditor? FromLayerField(
        ConsoleLayerField column,
        string? sectionName,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        if (FieldTypeFor(column) is not { } fieldType)
        {
            return null;
        }

        var field = new StudioFormFieldEditor
        {
            FieldId = FormBuilderDesignerCatalog.GenerateUniqueFieldId(column.Name, existingFields),
            Label = !string.IsNullOrWhiteSpace(column.Alias)
                ? column.Alias
                : FormBuilderDesignerCatalog.HumanizeColumnName(column.Name),
            Group = sectionName ?? string.Empty,
            Type = fieldType.WireType,
            Appearance = fieldType.Appearance,
            TargetField = column.Name,
            DefaultValue = column.DefaultValueText ?? string.Empty
        };

        ApplyLayerDomain(field, column);
        return field;
    }

    public static void ApplyLayerDomain(StudioFormFieldEditor field, ConsoleLayerField column)
    {
        if (HasCodedValues(column))
        {
            field.Type = FieldTypeFor(column)?.WireType ?? "choice";
            field.DomainKind = "coded";
            field.Choices = string.Join(
                '\n',
                column.CodedValues.Select(v =>
                    string.IsNullOrWhiteSpace(v.Label) || string.Equals(v.Code, v.Label, StringComparison.Ordinal)
                        ? v.Code
                        : $"{v.Code}={v.Label}"));
            if (field.Appearance is not ("dropdown" or "radio" or "checkboxes" or "toggle"))
            {
                field.Appearance = ChoiceAppearanceOf(column);
            }
        }
        else if (column.DomainKind == ConsoleDomainKind.Range
            && (column.RangeMin is not null || column.RangeMax is not null))
        {
            field.DomainKind = "range";
            field.RangeMin = column.RangeMin ?? string.Empty;
            field.RangeMax = column.RangeMax ?? string.Empty;
        }
    }

    public static string ShortLayerTypeLabel(string? rawType)
    {
        var attributeType = AttributeTypeOf(rawType);
        if (attributeType.Equals("OID", StringComparison.OrdinalIgnoreCase))
        {
            return "OID";
        }

        return FieldTypeByAttributeType.TryGetValue(attributeType, out var fieldType)
            ? fieldType.WireType switch
            {
                "integer" => "Integer",
                "number" => "Decimal",
                "boolean" => "Yes / No",
                "date" => "Date",
                "datetime" => "DateTime",
                "uuid" => "GUID",
                "json" => "JSON",
                _ => "Text"
            }
            : attributeType.Length == 0 ? "Unknown" : attributeType;
    }

    // Coded values keep the type of the attribute; only text attributes take the choice type.
    private static (string WireType, string Appearance)? FieldTypeFor(ConsoleLayerField column)
    {
        if (!FieldTypeByAttributeType.TryGetValue(AttributeTypeOf(column.Type), out var fieldType))
        {
            return null;
        }

        return HasCodedValues(column)
            ? (fieldType == Text ? "choice" : fieldType.WireType, ChoiceAppearanceOf(column))
            : fieldType;
    }

    private static bool HasCodedValues(ConsoleLayerField column) =>
        column.DomainKind == ConsoleDomainKind.CodedValue && column.CodedValues.Count > 0;

    private static string ChoiceAppearanceOf(ConsoleLayerField column) => column.CodedValues.Count <= 4 ? "radio" : "dropdown";

    private static string AttributeTypeOf(string? rawType) =>
        (rawType ?? string.Empty).Replace(GeoServicesTypePrefix, string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
}
