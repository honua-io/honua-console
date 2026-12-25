using System.Text.Json.Nodes;
using Bunit;
using static Honua.Console.Shell.Tests.LayerStyleEditorHost;

namespace Honua.Console.Shell.Tests;

public sealed class LayerStyleSwitchSequenceTests
{
    private const string UniqueValues = """
        { "type": "uniqueValue", "field1": "zoning", "field2": "district", "defaultSymbol": { "type": "esriPFS", "url": "other.png" },
          "uniqueValueInfos": [ { "value": "a", "symbol": { "type": "esriSFS", "style": "esriSFSCross", "color": [255, 0, 0, 200] } } ] }
        """;

    private const string Heatmap = """{ "type": "heatmap", "blurRadius": 10, "field": "weight" }""";

    private const string RestoreButton = "[data-style-restore-renderer]";

    // The renderer type of a stored renderer without controls is shown as the single symbol choice.
    private static readonly string[] Types = ["simple", "uniqueValue", "classBreaks"];

    [Fact]
    public void AnEditThatWasSavedIsNotUndoneByTheSwitchesAfterIt()
    {
        using var editor = Open(UniqueValues);
        editor.SelectRenderer("classBreaks");
        editor.SelectRenderer("uniqueValue");
        ChangeColor(editor, "#00ff00");
        var saved = editor.Save();

        editor.SelectRenderer("classBreaks");

        Assert.Empty(editor.Page.FindAll(RestoreButton));
        editor.SelectRenderer("uniqueValue");
        AssertSameJson(saved, editor.ShownDrawing);
    }

    [Fact]
    public void ARendererWithoutControlsIsNotBroughtBackInPlaceOfALaterOne()
    {
        using var editor = Open(Heatmap);
        editor.SelectRenderer("uniqueValue");
        editor.SelectRenderer("simple");
        editor.Page.Find("[data-style-replace-renderer]").Click();
        var single = editor.ShownDrawing;

        editor.SelectRenderer("uniqueValue");

        Assert.Empty(editor.Page.FindAll(RestoreButton));
        editor.SelectRenderer("simple");
        AssertSameJson(single, editor.ShownDrawing);
    }

    [Fact]
    public void AReplacedRendererWithoutControlsCanBeBroughtBackUntilTheNewOneIsSaved()
    {
        using var editor = Open(Heatmap);
        editor.Page.Find("[data-style-replace-renderer]").Click();
        editor.Page.Find(RestoreButton).Click();
        AssertSameJson(JsonNode.Parse(Heatmap), editor.ShownDrawing["renderer"]);

        editor.Page.Find("[data-style-replace-renderer]").Click();
        editor.Save();

        Assert.Empty(editor.Page.FindAll($"{RestoreButton}, [data-style-new-renderer]"));
    }

    [Fact]
    public void ARendererSwitchedDuringASaveCanStillBeBroughtBack()
    {
        using var editor = Open(Heatmap);
        editor.TurnLabelsOn();
        editor.DelaySave();
        editor.Page.Find("[data-layer-style-save]").Click();
        editor.Page.Find("[data-style-replace-renderer]").Click();

        editor.AnswerSave();

        Assert.Single(editor.Page.FindAll(RestoreButton));
    }

    [Fact]
    public void ChoosingTheShownTypeChangesNothing()
    {
        using var editor = Open(Heatmap);
        editor.Page.Find("[data-style-replace-renderer]").Click();
        var single = editor.ShownDrawing;

        editor.SelectRenderer("simple");

        AssertSameJson(single, editor.ShownDrawing);
        Assert.Single(editor.Page.FindAll(RestoreButton));
    }

    public static TheoryData<string, int> Sequences()
    {
        var sequences = new TheoryData<string, int>();
        foreach (var seed in Enumerable.Range(1, 12))
        {
            sequences.Add(UniqueValues, seed);
            sequences.Add(Heatmap, seed);
        }

        return sequences;
    }

    [Theory]
    [MemberData(nameof(Sequences))]
    public void EverySwitchBringsBackTheLatestRenderer(string stored, int seed)
    {
        using var editor = Open(stored);
        var steps = new Random(seed);
        var expected = new ExpectedRenderers(editor);
        for (var step = 1; step <= 40; step++)
        {
            switch (steps.Next(6))
            {
                case 0:
                    expected.Replace();
                    break;
                case 1:
                    expected.BringBack();
                    break;
                case 2:
                    expected.Save();
                    break;
                case 3:
                    ChangeColor(editor, $"#0000{step:x2}");
                    break;
                default:
                    expected.Select(Types[steps.Next(Types.Length)]);
                    break;
            }

            Assert.Equal(expected.OffersBringBack, editor.Page.FindAll(RestoreButton).Count == 1);
        }
    }

    private static LayerStyleEditorHost Open(string renderer) =>
        new(new JsonObject { ["renderer"] = JsonNode.Parse(renderer), ["transparency"] = 35, ["futureSetting"] = 1 });

    private static void ChangeColor(LayerStyleEditorHost editor, string color)
    {
        var inputs = editor.Page.FindAll("[data-style-unique-row='0'] input[type=color], [data-style-break-row='0'] input[type=color], [data-style-fill-color]");
        if (inputs.Count > 0) inputs[0].Change(color);
    }

    // Holds the rules: a type button gives the latest renderer of its type, and "Bring back" the one before the latest switch.
    private sealed class ExpectedRenderers(LayerStyleEditorHost editor)
    {
        private readonly Dictionary<string, JsonObject> _latest = [];
        private JsonObject? _beforeSwitch;

        public bool OffersBringBack => _beforeSwitch is not null && !IsOffered(_beforeSwitch);

        public void Select(string type)
        {
            var before = editor.ShownDrawing;
            var isShown = Choice(before) == type;
            _latest[Choice(before)] = before;
            editor.SelectRenderer(type);
            if (_latest.TryGetValue(type, out var latest)) AssertSameJson(latest, editor.ShownDrawing);
            else Assert.Equal(type, Type(editor.ShownDrawing));
            if (!isShown) _beforeSwitch = latest is null ? before : null;
        }

        public void Replace()
        {
            if (editor.Page.FindAll("[data-style-replace-renderer]").Count == 0) return;
            _beforeSwitch = editor.ShownDrawing;
            editor.Page.Find("[data-style-replace-renderer]").Click();
            Assert.Equal("simple", Type(editor.ShownDrawing));
        }

        public void BringBack()
        {
            if (!OffersBringBack) return;
            var shown = editor.ShownDrawing;
            _latest[Choice(shown)] = shown;
            editor.Page.Find(RestoreButton).Click();
            AssertSameJson(_beforeSwitch, editor.ShownDrawing);
            _beforeSwitch = null;
        }

        public void Save()
        {
            var edits = editor.Edits.Count;
            AssertSameJson(editor.ShownDrawing, editor.Save());
            if (editor.Edits.Count > edits) _beforeSwitch = null;
        }

        private static string Type(JsonObject drawing) => (string)drawing["renderer"]!["type"]!;

        private static string Choice(JsonObject drawing) => IsOffered(drawing) ? Type(drawing) : "simple";

        private static bool IsOffered(JsonObject drawing) => Types.Contains(Type(drawing));
    }
}
