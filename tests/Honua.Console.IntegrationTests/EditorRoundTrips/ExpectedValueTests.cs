using System.Text.Json.Nodes;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

public sealed class ExpectedValueTests
{
    private const string TwoOrigins = """{"allowedReferrers":["https://a.example","https://b.example"]}""";
    private const string FieldSettings = """{"category":{"sectionRule":{"value":"Alpha"}},"height":{"laterSetting":true}}""";

    [Fact]
    public void TheExpectedValues_AreAccepted()
    {
        Assert.Empty(AfterTheChange(new ApiKeyLimitsEditor(), TwoOrigins, """{"allowedReferrers":["https://a.example"]}"""));
        Assert.Empty(AfterTheChange(new AlertRuleEditor(), """{"ruleName":"High buildings"}""", """{"ruleName":"Tall buildings"}"""));
        Assert.Empty(AfterTheChange(
            new FormEditor(),
            Form("Alpha", FieldSettings),
            Form("Bravo", """{"category":{"sectionRule":{"value":"Bravo"}},"height":{"laterSetting":true}}""")));
    }

    [Theory]
    [InlineData("""{"allowedReferrers":[]}""")]
    [InlineData("""{"allowedReferrers":["https://b.example"]}""")]
    [InlineData(TwoOrigins)]
    public void AListWithOtherEntries_IsUnexpected(string stored) =>
        Assert.NotEmpty(AfterTheChange(new ApiKeyLimitsEditor(), TwoOrigins, stored));

    [Theory]
    [InlineData("""{"ruleName":""}""")]
    [InlineData("""{"ruleName":null}""")]
    [InlineData("{}")]
    public void ATextThatIsClearedOrRemoved_IsUnexpected(string stored) =>
        Assert.NotEmpty(AfterTheChange(new AlertRuleEditor(), """{"ruleName":"High buildings"}""", stored));

    [Theory]
    [InlineData("""{"category":{"sectionRule":{"value":"Bravo"}},"height":{}}""")]
    [InlineData("""{"category":{"sectionRule":{"value":"Bravo"}}}""")]
    [InlineData(FieldSettings)]
    public void FieldSettingsThatLoseAPart_AreUnexpected(string stored) =>
        Assert.NotEmpty(AfterTheChange(new FormEditor(), Form("Alpha", FieldSettings), Form("Bravo", stored)));

    [Fact]
    public void AStampOfTheServer_MayChangeButNotDisappear()
    {
        const string before = """{"updatedAt":"2026-12-24T00:00:00Z"}""";
        var editor = new ApiKeyLimitsEditor();

        Assert.Empty(AfterAnUnchangedSave(editor, before, """{"updatedAt":"2026-12-25T00:00:00Z"}"""));
        Assert.NotEmpty(AfterAnUnchangedSave(editor, before, """{"updatedAt":null}"""));
    }

    private static IReadOnlyList<JsonDifference> AfterTheChange(StoredDocumentEditor editor, string before, string after) =>
        editor.UnexpectedAfterTheChange(JsonNode.Parse(before)!, JsonNode.Parse(after)!);

    private static IReadOnlyList<JsonDifference> AfterAnUnchangedSave(StoredDocumentEditor editor, string before, string after) =>
        editor.UnexpectedAfterAnUnchangedSave(JsonNode.Parse(before)!, JsonNode.Parse(after)!);

    private static string Form(string ruleValue, string fieldSettings) => FormEditor.OpenFieldSettings(new JsonObject
    {
        ["package"] = new JsonObject
        {
            ["fields"] = new JsonArray(new JsonObject(), new JsonObject { ["visibility"] = new JsonObject { ["value"] = ruleValue } }),
            ["metadata"] = new JsonObject { ["honua.formBuilder.fieldUi"] = fieldSettings }
        }
    }).ToJsonString();
}
