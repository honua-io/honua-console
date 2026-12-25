using System.Text.Json;
using System.Text.Json.Nodes;
using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed record CaseVerdict(string Verdict, string? Shows = null);

internal sealed record KnownDisagreement(string Issue, string ServerVerdict, string? ServerCode = null);

internal sealed record CaseField(string? Attribute = null, string? Palette = null, Dictionary<string, JsonElement>? Settings = null);

internal sealed record PublishCase(string Name, string GeometryColumn, CaseVerdict Expected)
{
    public bool NewServiceNamedAsExisting { get; init; }
}

internal sealed record FormCase(string Name, CaseField[] Fields, CaseVerdict Expected)
{
    public const string Accepted = "accepted";
    public const string Refused = "refused";

    public required JsonObject Answers { get; init; }

    public string? PhotoFor { get; init; }

    public KnownDisagreement? KnownDisagreement { get; init; }

    // The form as the builder makes it from the same clicks.
    public StudioFormEditorState Build()
    {
        var form = new StudioFormEditorState { Title = Name, RequiresGeometry = false };
        foreach (var added in Fields)
        {
            var field = added.Palette is { } palette
                ? new StudioFormFieldEditor { FieldId = palette, Label = palette, Type = FormBuilderDesignerCatalog.Presets.Single(item => item.Id == palette).WireType }
                : FormBuilderLayerMapper.FromLayerField(FormAndPublishCases.AttributeNamed(added.Attribute!), null, form.Fields)!;
            Apply(added.Settings, field);
            form.AcceptAttachmentsOf(field);
            form.Fields.Add(field);
        }

        return form;
    }

    private static void Apply(Dictionary<string, JsonElement>? settings, StudioFormFieldEditor field)
    {
        foreach (var (name, value) in settings ?? [])
        {
            var property = typeof(StudioFormFieldEditor).GetProperty(name)!;
            property.SetValue(field, value.Deserialize(property.PropertyType));
        }
    }
}

internal sealed record FormAndPublishCases(Dictionary<string, string> Attributes, FormCase[] Forms, PublishCase[] Publishes)
{
    public static FormAndPublishCases All { get; } = JsonSerializer.Deserialize<FormAndPublishCases>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "EditorRoundTrips", "form-and-publish-cases.json")), JsonSerializerOptions.Web)!;

    public static TheoryData<string> FormNames => [.. All.Forms.Select(form => form.Name)];

    public static TheoryData<string> PublishNames => [.. All.Publishes.Select(publish => publish.Name)];

    public static ConsoleLayerField AttributeNamed(string name) => new() { Name = name, Type = All.Attributes[name] };
}
