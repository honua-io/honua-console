using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

internal static class LayerStylePopupCodec
{
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static PopupInfoParseResult ParsePopupInfo(
        string? json,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var model = new LayerPopupStyleModel();
        var availableFields = (fields ?? []).Where(LayerStyleColorHelper.IsAttributeField).ToArray();
        if (string.IsNullOrWhiteSpace(json))
        {
            SeedDefaultPopupFields(model, availableFields);
            return PopupInfoParseResult.Valid(model);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                SeedDefaultPopupFields(model, availableFields);
                return PopupInfoParseResult.Invalid(model, "popupInfo must be a JSON object.");
            }

            model.SourceJson = json;
            ApplyPopupRoot(doc.RootElement, model, availableFields);
            return PopupInfoParseResult.Valid(model);
        }
        catch (JsonException ex)
        {
            SeedDefaultPopupFields(model, availableFields);
            return PopupInfoParseResult.Invalid(model, ex.Message);
        }
    }

    public static string SerializePopupInfo(LayerPopupStyleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var root = LayerStyleColorHelper.ParseBaseObject(model.SourceJson);
        root["title"] = model.TitleTemplate ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(model.DescriptionTemplate))
        {
            root["description"] = model.DescriptionTemplate;
        }
        else
        {
            root.Remove("description");
        }

        root["fieldInfos"] = BuildPopupFieldInfos(model.FieldInfos);
        return root.ToJsonString(WriteOptions);
    }

    private static void ApplyPopupRoot(
        JsonElement root,
        LayerPopupStyleModel model,
        IReadOnlyList<ConsoleLayerField> availableFields)
    {
        model.TitleTemplate = LayerStyleColorHelper.GetStringOrNull(root, "title") ?? string.Empty;
        model.DescriptionTemplate = LayerStyleColorHelper.GetStringOrNull(root, "description") ?? string.Empty;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ReadPopupFieldInfos(root, model, seen))
        {
            AppendMissingFieldsHidden(model, availableFields, seen);
            return;
        }

        SeedDefaultPopupFields(model, availableFields);
    }

    private static bool ReadPopupFieldInfos(JsonElement root, LayerPopupStyleModel model, HashSet<string> seen)
    {
        if (!root.TryGetProperty("fieldInfos", out var fieldInfos) || fieldInfos.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in fieldInfos.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var fieldName = LayerStyleColorHelper.GetStringOrNull(item, "fieldName");
            if (string.IsNullOrWhiteSpace(fieldName)) continue;

            var label = LayerStyleColorHelper.GetStringOrNull(item, "label") ?? fieldName;
            var visible = !item.TryGetProperty("visible", out var vis) || vis.ValueKind != JsonValueKind.False;
            model.FieldInfos.Add(new LayerPopupFieldModel
            {
                FieldName = fieldName,
                Label = label,
                Visible = visible,
                SourceJson = item.GetRawText()
            });
            seen.Add(fieldName);
        }

        return true;
    }

    private static void SeedDefaultPopupFields(LayerPopupStyleModel model, IReadOnlyList<ConsoleLayerField> fields)
    {
        foreach (var field in fields)
        {
            model.FieldInfos.Add(new LayerPopupFieldModel
            {
                FieldName = field.Name,
                Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                Visible = !field.Hidden
            });
        }
    }

    private static void AppendMissingFieldsHidden(
        LayerPopupStyleModel model,
        IReadOnlyList<ConsoleLayerField> fields,
        HashSet<string> seen)
    {
        foreach (var field in fields)
        {
            if (seen.Contains(field.Name)) continue;
            model.FieldInfos.Add(new LayerPopupFieldModel
            {
                FieldName = field.Name,
                Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                Visible = false
            });
        }
    }

    private static JsonArray BuildPopupFieldInfos(List<LayerPopupFieldModel> fields)
    {
        var array = new JsonArray();
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.FieldName)) continue;
            var entry = LayerStyleColorHelper.ParseBaseObject(field.SourceJson);
            entry["fieldName"] = field.FieldName;
            entry["label"] = string.IsNullOrWhiteSpace(field.Label) ? field.FieldName : field.Label;
            entry["visible"] = field.Visible;
            array.Add(entry);
        }

        return array;
    }
}
