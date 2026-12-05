using System.Globalization;

namespace Honua.Console.Shell.Models;

public static class FormBuilderLayerMapper
{
    public static StudioFormFieldEditor FromLayerField(
        ConsoleLayerField column,
        string? sectionName,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var fieldId = FormBuilderDesignerCatalog.GenerateUniqueFieldId(column.Name, existingFields);
        var (wireType, appearance) = MapLayerColumnType(column);
        var field = new StudioFormFieldEditor
        {
            FieldId = fieldId,
            Label = !string.IsNullOrWhiteSpace(column.Alias)
                ? column.Alias
                : FormBuilderDesignerCatalog.HumanizeColumnName(column.Name),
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

        if (IsDecimalType(normalized))
        {
            return ("number", "decimal");
        }

        if (IsIntegerType(normalized))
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

    private static bool IsDecimalType(string normalized) =>
        normalized.Contains("double", StringComparison.Ordinal)
        || normalized.Contains("float", StringComparison.Ordinal)
        || normalized.Contains("single", StringComparison.Ordinal)
        || normalized.Contains("numeric", StringComparison.Ordinal)
        || normalized.Contains("decimal", StringComparison.Ordinal);

    private static bool IsIntegerType(string normalized) =>
        normalized.Contains("int", StringComparison.Ordinal)
        || normalized.Contains("small", StringComparison.Ordinal)
        || normalized.Contains("oid", StringComparison.Ordinal)
        || normalized.Contains("number", StringComparison.Ordinal);
}
