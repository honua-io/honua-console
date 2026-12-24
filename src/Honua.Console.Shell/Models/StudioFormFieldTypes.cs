namespace Honua.Console.Shell.Models;

public static class StudioFormFieldTypes
{
    public static IReadOnlyList<string> All { get; } =
        ["text", "integer", "number", "boolean", "date", "datetime", "choice", "uuid", "json", "geometry", "attachment"];

    public static bool TakesAttachments(string? type) => Normalize(type) is "attachment" or "media";

    public static bool IsBoolean(string? type) => ValueKindOf(type) == StudioFormValueKind.Boolean;

    public static bool IsNumeric(string? type) => ValueKindOf(type) is StudioFormValueKind.Integer or StudioFormValueKind.Number;

    // Types that take a choice control when the field has coded values, although the type itself is not a choice.
    public static bool HasChoiceControlWhenCoded(string? type) =>
        ValueKindOf(type) is not (StudioFormValueKind.Unspecified or StudioFormValueKind.Text) || Normalize(type) is "date" or "datetime";

    // The JSON form in which honua-server accepts a value of this field type.
    internal static StudioFormValueKind ValueKindOf(string? type) => Normalize(type) switch
    {
        "integer" or "int" => StudioFormValueKind.Integer,
        "number" or "decimal" or "double" => StudioFormValueKind.Number,
        "boolean" or "bool" => StudioFormValueKind.Boolean,
        "text" or "string" or "email" or "barcode" or "choice" or "date" or "datetime" => StudioFormValueKind.Text,
        "uuid" or "guid" => StudioFormValueKind.Uuid,
        "json" => StudioFormValueKind.Json,
        _ => StudioFormValueKind.Unspecified
    };

    private static string Normalize(string? type) => (type ?? string.Empty).Trim().ToLowerInvariant();
}

internal enum StudioFormValueKind
{
    Unspecified,
    Text,
    Integer,
    Number,
    Boolean,
    Uuid,
    Json
}
