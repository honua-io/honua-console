using System.Net;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ConsoleAlertRulesClientTests
{
    private const string NinetySecondDwell = """{"dwellSeconds":90,"note":"kept"}""";

    [Theory]
    [InlineData(2, 90)]
    [InlineData(3, 180)]
    public void SavingADwellRule_ChangesOnlyTheEditedDwellTime(int shownMinutes, int expectedSeconds)
    {
        var stored = BuildDwellRule() with { ConditionsJson = NinetySecondDwell };

        var saved = ConditionsAfterSaving(stored, condition => condition with { DwellMinutes = shownMinutes });

        AssertSameJson($$"""{"dwellSeconds":{{expectedSeconds}},"note":"kept"}""", saved);
    }

    [Theory]
    [InlineData("speed", "60", 60)]
    [InlineData("speed", "75", 75)]
    [InlineData("speed ", "60", 60)]
    public void SavingAThresholdRule_StoresWhatTheFormShowsAndKeepsTheRest(string storedField, string threshold, int expectedValue)
    {
        var stored = BuildThresholdRule() with
        {
            ConditionsJson = $$"""{"field":"{{storedField}}","operator":">","value":60,"note":"kept"}"""
        };

        var saved = ConditionsAfterSaving(stored, condition => condition with { Subject = condition.Subject.Trim(), Threshold = threshold });

        AssertSameJson($$"""{"field":"speed","operator":">","value":{{expectedValue}},"note":"kept"}""", saved);
    }

    [Theory]
    [InlineData("enter")]
    [InlineData("exit")]
    public void SavingAZoneRule_KeepsItsStoredConditions(string trigger)
    {
        var stored = BuildDwellRule() with { TriggerType = trigger, ConditionsJson = """{"note":"kept"}""" };

        AssertSameJson("""{"note":"kept"}""", ConditionsAfterSaving(stored, condition => condition));
    }

    [Fact]
    public void ChangingTheTriggerType_DropsTheConditionsOfTheOldType()
    {
        var stored = BuildDwellRule() with { ConditionsJson = NinetySecondDwell };

        var saved = ConditionsAfterSaving(stored, condition => condition with { Subject = "zone:enter", Operator = "enter", DwellMinutes = null });

        AssertSameJson("{}", saved);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("""{"dwellSeconds":90,"dwellSeconds":120}""")]
    public void StoredConditionsThatCannotBeRead_AreReplacedByTheForm(string unreadable)
    {
        var stored = BuildDwellRule() with { ConditionsJson = unreadable };

        AssertSameJson("""{"dwellSeconds":300}""", ConditionsAfterSaving(stored, condition => condition with { DwellMinutes = 5 }));
    }

    [Fact]
    public async Task SavingAndTestingARule_SendTheMergedConditions()
    {
        var stored = BuildDwellRule() with { ConditionsJson = NinetySecondDwell };
        List<(HttpMethod Method, JsonNode Body)> sent = [];
        var data = CreateDataSource(new RecordingHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                return IsRule(request)
                    ? Envelope(stored, OperateObservabilityJsonContext.Default.AlertRuleEnvelope)
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            sent.Add((request.Method, ReadBody(request)));
            return IsRulesTest(request)
                ? Envelope(BuildValidation(isValid: true), OperateObservabilityJsonContext.Default.AlertRuleTestEnvelope)
                : Envelope(stored, OperateObservabilityJsonContext.Default.AlertRuleEnvelope);
        }));
        var edit = Edit(stored, OperateAlertRuleMapper.MapCondition(stored));

        Assert.True((await data.TestRuleAsync(edit)).Succeeded);
        Assert.True((await data.SaveRuleAsync(edit)).Succeeded);

        Assert.Equal([HttpMethod.Post, HttpMethod.Post, HttpMethod.Put], sent.Select(request => request.Method));
        Assert.All(sent, request =>
            AssertSameJson(NinetySecondDwell, (request.Body["rule"] ?? request.Body)["conditionsJson"]!.GetValue<string>()));
    }

    [Fact]
    public async Task CreatingAThresholdRule_TrimsTheFieldAndTheOperator()
    {
        JsonNode? sent = null;
        var data = CreateDataSource(new RecordingHandler(request =>
        {
            sent = ReadBody(request);
            return Envelope(BuildThresholdRule(), OperateObservabilityJsonContext.Default.AlertRuleEnvelope);
        }));

        var created = await data.CreateRuleAsync(new OperateAlertRuleDraft(
            "vehicles", LayerId: 0, "Speeding", "threshold",
            new OperateAlertRuleCondition(" speed ", " > ", "60"), DeliveryChannels: []));

        Assert.True(created.Succeeded);
        AssertSameJson("""{"field":"speed","operator":">","value":60}""", sent!["conditionsJson"]!.GetValue<string>());
    }

    private static OperateAlertRuleEdit Edit(AlertRuleResponse stored, OperateAlertRuleCondition condition) =>
        new(RuleId.ToString(), stored.RuleName, stored.IsActive, condition, stored.Channels!);

    private static string ConditionsAfterSaving(AlertRuleResponse stored, Func<OperateAlertRuleCondition, OperateAlertRuleCondition> edit)
    {
        var edited = Edit(stored, edit(OperateAlertRuleMapper.MapCondition(stored)));
        Assert.True(OperateAlertRuleMapper.TryBuildRequest(edited, stored, out var request, out var error), error);
        return request.ConditionsJson;
    }

    private static JsonNode ReadBody(HttpRequestMessage request) =>
        JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;

    private static void AssertSameJson(string expected, string actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), $"Expected {expected}, but got {actual}");
}
