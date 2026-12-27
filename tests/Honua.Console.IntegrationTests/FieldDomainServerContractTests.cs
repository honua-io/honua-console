using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed class FieldDomainServerContractTests
{
    private const string RangeRefusal = "Domain for field 'score' must use type 'codedValue'.";

    [Theory]
    [InlineData("Integer")]
    [InlineData("BigInteger")]
    [InlineData("Double")]
    [InlineData("Float")]
    [InlineData("Decimal")]
    public async Task CodesOnANumericServerField_AreSentAsNumbers(string serverType)
    {
        var server = new FieldsServer(serverType, domain: null);

        var result = await Operation(server).SetCodedValueDomainAsync(7, ScoreCodes([new("1", "Low"), new("2", "High")]));

        Assert.True(result.Succeeded, result.Detail);
        var codes = JsonDocument.Parse(server.UpdateBody!).RootElement.GetProperty("fields")[0].GetProperty("domain").GetProperty("codedValues");
        Assert.All(codes.EnumerateArray(), code => Assert.Equal(JsonValueKind.Number, code.GetProperty("code").ValueKind));
    }

    [Fact]
    public async Task ATextCodeOnAnIntegerServerField_IsRefusedBeforeSaving()
    {
        var server = new FieldsServer("Integer", domain: null);

        var result = await Operation(server).SetCodedValueDomainAsync(7, ScoreCodes([new("abc", "Unknown")]));

        Assert.False(result.Succeeded);
        Assert.Null(server.UpdateBody);
    }

    [Fact]
    public async Task ARefusedRangeDomain_IsExplained()
    {
        var server = new FieldsServer("Double", domain: null) { RefuseUpdate = true };

        var result = await Operation(server).SetDomainAsync(7, new ConsoleDomainAuthoring
        {
            FieldName = "score",
            Kind = ConsoleDomainKind.Range,
            RangeMin = "0",
            RangeMax = "100"
        });

        Assert.False(result.Succeeded);
        Assert.Equal([0d, 100d], JsonDocument.Parse(server.UpdateBody!).RootElement.GetProperty("fields")[0].GetProperty("domain").GetProperty("range").EnumerateArray().Select(bound => bound.GetDouble()));
        Assert.Contains("range domains", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("must use type 'codedValue'", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAliasChangeRefusedBecauseOfAStoredRangeDomain_SaysNothingChanged()
    {
        var server = new FieldsServer("Integer", domain: """{"name":"score_range","type":"range","range":[0,100]}""") { RefuseUpdate = true };

        var result = await Operation(server).SetFieldConfigurationAsync(
            7, new ConsoleFieldConfigurationChange { FieldName = "score", Alias = "Score", Hidden = true });

        Assert.False(result.Succeeded);
        Assert.Contains("range domain", result.Detail, StringComparison.Ordinal);
        Assert.Contains("not saved", result.Detail, StringComparison.Ordinal);
    }

    private const string LargeRange =
        """{"name":"score_range","type":"range","range":[9007199254740993,9007199254740995],"mergePolicy":"esriMPTSumValues","source":"survey"}""";

    private const string DescribedCodes =
        """{"name":"score_codes","type":"codedValue","source":"survey","codedValues":[{"code":9007199254740993,"name":"Low","color":"red"},{"code":2,"name":"High"}]}""";

    [Theory]
    [InlineData(LargeRange)]
    [InlineData(DescribedCodes)]
    public async Task AnAliasChange_SendsTheStoredDomainBackUnchanged(string stored)
    {
        var server = new FieldsServer("BigInteger", stored);

        var result = await Operation(server).SetFieldConfigurationAsync(
            7, new ConsoleFieldConfigurationChange { FieldName = "score", Alias = "Score" });

        Assert.True(result.Succeeded, result.Detail);
        AssertStored(stored, server);
    }

    [Fact]
    public async Task EditingOneRangeBound_KeepsLargeIntegersPolicyAndUnknownProperties()
    {
        var server = new FieldsServer("BigInteger", LargeRange);

        await EditDomainAsync(server, modal =>
        {
            Assert.Equal("9007199254740993", modal.Find("[data-domain-range-min]").GetAttribute("value"));
            modal.Find("[data-domain-range-max]").Change("9007199254740997");
        });

        AssertStored(LargeRange.Replace("9007199254740995", "9007199254740997", StringComparison.Ordinal), server);
    }

    [Fact]
    public async Task EditingOneCodedValueLabel_KeepsLargeCodesAndUnknownProperties()
    {
        var server = new FieldsServer("BigInteger", DescribedCodes);

        await EditDomainAsync(server, modal => modal.Find("[data-coded-label]").Change("Lowest"));

        AssertStored(DescribedCodes.Replace("Low", "Lowest", StringComparison.Ordinal), server);
    }

    [Fact]
    public async Task ACodeWrittenAnotherWay_KeepsItsUnknownProperties()
    {
        var server = new FieldsServer("BigInteger", DescribedCodes);

        await EditDomainAsync(server, modal => modal.Find("[data-coded-code]").Change("9007199254740993.0"));

        AssertStored(DescribedCodes.Replace("9007199254740993", "9007199254740993.0", StringComparison.Ordinal), server);
    }

    [Fact]
    public async Task ANumericCodeStoredAsText_KeepsItsUnknownProperties()
    {
        var server = new FieldsServer("BigInteger", DescribedCodes.Replace("9007199254740993", "\"9007199254740993\"", StringComparison.Ordinal));

        await EditDomainAsync(server, modal => modal.Find("[data-coded-label]").Change("Lowest"));

        AssertStored(DescribedCodes.Replace("Low", "Lowest", StringComparison.Ordinal), server);
    }

    [Fact]
    public async Task ReplacingTheCodedValueList_KeepsUnknownPropertiesOfTheCodesThatStay()
    {
        var server = new FieldsServer("BigInteger", DescribedCodes);

        await Operation(server).SetCodedValueDomainAsync(7, ScoreCodes([new("9007199254740993", "Low"), new("3", "Top")]));

        AssertStored(DescribedCodes.Replace("""{"code":2,"name":"High"}""", """{"code":3,"name":"Top"}""", StringComparison.Ordinal), server);
    }

    [Fact]
    public async Task TheConfirmation_NamesTheStoredPolicyThatWasKept()
    {
        var result = await Operation(new FieldsServer("BigInteger", LargeRange)).SetDomainAsync(7, new ConsoleDomainAuthoring
        {
            FieldName = "score",
            Kind = ConsoleDomainKind.Range,
            RangeMin = "1",
            RangeMax = "2",
            SplitPolicy = "esriSPTDuplicate"
        });

        Assert.Contains("merge=esriMPTSumValues, split=esriSPTDuplicate", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APolicyLeftUnchanged_KeepsTheStoredPolicy()
    {
        var server = new FieldsServer("BigInteger", LargeRange);

        await EditDomainAsync(server, modal => modal.Find("[data-domain-merge-policy]").Change(string.Empty));

        AssertStored(LargeRange, server);
    }

    [Theory]
    [InlineData("9007199254740993", "9007199254740993.0")]
    [InlineData("0.1", "1e-1")]
    [InlineData("-0", "0")]
    [InlineData("-2", "-1.5")]
    [InlineData("99", "100")]
    public async Task RangeBoundsInOrderByExactValue_AreAccepted(string minimum, string maximum) =>
        Assert.True((await SetRangeAsync(minimum, maximum)).Succeeded);

    [Theory]
    [InlineData("-1.5", "-2")]
    [InlineData("1e400", "1e399")]
    [InlineData("0.01", "0.001")]
    public async Task RangeBoundsOutOfOrderByExactValue_AreRefused(string minimum, string maximum) =>
        Assert.False((await SetRangeAsync(minimum, maximum)).Succeeded);

    private static Task<ConsoleSetDomainResult> SetRangeAsync(string minimum, string maximum) =>
        Operation(new FieldsServer("Double", domain: null)).SetDomainAsync(7, new ConsoleDomainAuthoring
        {
            FieldName = "score",
            Kind = ConsoleDomainKind.Range,
            RangeMin = minimum,
            RangeMax = maximum
        });

    [Theory]
    [InlineData("9007199254740993", "9007199254740992")]
    [InlineData("1000000000000000000000000000001", "1000000000000000000000000000000")]
    public async Task LargeRangeBoundsInTheWrongOrder_AreRefused(string minimum, string maximum)
    {
        var server = new FieldsServer("BigInteger", LargeRange);

        await EditDomainAsync(server, modal =>
        {
            modal.Find("[data-domain-range-min]").Change(minimum);
            modal.Find("[data-domain-range-max]").Change(maximum);
            modal.Find("[data-domain-save]").Click();
            Assert.Contains("less than or equal", modal.Find("[data-domain-validation-error]").TextContent, StringComparison.Ordinal);
        });

        Assert.Null(server.UpdateBody);
    }

    [Theory]
    [InlineData(".5", "0.5")]
    [InlineData("-.5", "-0.5")]
    [InlineData("1e3", "1e3")]
    [InlineData("0012", "12")]
    [InlineData("-00.5", "-0.5")]
    [InlineData("0", "0")]
    public async Task ABoundTheBrowserAccepts_IsSentAsAJsonNumber(string typed, string sent)
    {
        var server = new FieldsServer("Double", """{"name":"score_range","type":"range","range":[-10,5000]}""");

        await EditDomainAsync(server, modal => modal.Find("[data-domain-range-min]").Change(typed));

        Assert.Equal(sent, SentDomain(server).GetProperty("range")[0].GetRawText());
    }

    [Theory]
    [InlineData("[data-domain-merge-policy]", "esriMPTDefaultValue")]
    [InlineData("[data-domain-split-policy]", "esriSPTDuplicate")]
    public async Task ChoosingUnchangedPolicy_DoesNotCountAsUnsavedChange(string selector, string differentPolicy)
    {
        const string domainWithBothPolicies =
            """{"name":"score_range","type":"range","range":[0,100],"mergePolicy":"esriMPTSumValues","splitPolicy":"esriSPTGeometryRatio"}""";
        var field = Assert.Single((await Operation(new FieldsServer("Integer", domainWithBothPolicies)).GetFieldsAsync(7)).Fields);
        var unsavedCounts = new List<int>();
        using var context = new BunitContext();
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-overlay-focus.js").Mode = JSRuntimeMode.Loose;
        var modal = context.Render<LayerDomainEditorModal>(parameters => parameters
            .Add(component => component.Field, field)
            .Add(component => component.UnsavedCountChanged, count => unsavedCounts.Add(count)));

        modal.Find(selector).Change(string.Empty);
        Assert.Equal(0, unsavedCounts.LastOrDefault());

        modal.Find(selector).Change(differentPolicy);
        Assert.Equal(1, unsavedCounts.Last());

        modal.Find(selector).Change(string.Empty);
        Assert.Equal(0, unsavedCounts.Last());
    }

    [Fact]
    public async Task SwitchingFromRangeToCodedValue_DropsUnknownMembersFromOldType()
    {
        var server = new FieldsServer("BigInteger", LargeRange);

        await EditDomainAsync(server, modal =>
        {
            modal.Find("[data-domain-type]").Change(ConsoleDomainKind.CodedValue.ToString());
            modal.Find("[data-coded-code]").Change("1");
            modal.Find("[data-coded-label]").Change("One");
        });

        Assert.False(SentDomain(server).TryGetProperty("source", out _));
    }

    [Fact]
    public async Task SwitchingFromCodedValueToRange_DropsUnknownMembersFromOldType()
    {
        var server = new FieldsServer("BigInteger", DescribedCodes);

        await EditDomainAsync(server, modal =>
        {
            modal.Find("[data-domain-type]").Change(ConsoleDomainKind.Range.ToString());
            modal.Find("[data-domain-range-min]").Change("0");
            modal.Find("[data-domain-range-max]").Change("10");
        });

        Assert.False(SentDomain(server).TryGetProperty("source", out _));
    }

    [Fact]
    public async Task EditingLabelOfTextCodeWithSpaces_KeepsSpacesAndUnknownProperties()
    {
        const string spacedCodeDomain =
            """{"name":"status_codes","type":"codedValue","codedValues":[{"code":" A ","name":"Alpha","color":"blue"}]}""";
        var server = new FieldsServer("String", spacedCodeDomain);

        await EditDomainAsync(server, modal => modal.Find("[data-coded-label]").Change("Alpha updated"));

        AssertStored(spacedCodeDomain.Replace("Alpha", "Alpha updated", StringComparison.Ordinal), server);
    }

    private static async Task EditDomainAsync(FieldsServer server, Action<IRenderedComponent<LayerDomainEditorModal>> edit)
    {
        var operation = Operation(server);
        var field = Assert.Single((await operation.GetFieldsAsync(7)).Fields);
        using var context = new BunitContext();
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-overlay-focus.js").Mode = JSRuntimeMode.Loose;
        var modal = context.Render<LayerDomainEditorModal>(parameters => parameters
            .Add(component => component.Field, field)
            .Add(component => component.OnSave, authoring => operation.SetDomainAsync(7, authoring)));
        edit(modal);
        await modal.Find("[data-domain-save]").ClickAsync(new());
    }

    private static JsonElement SentDomain(FieldsServer server) =>
        JsonDocument.Parse(server.UpdateBody!).RootElement.GetProperty("fields")[0].GetProperty("domain");

    private static void AssertStored(string expected, FieldsServer server) =>
        Assert.Equal(Canonical(JsonDocument.Parse(expected).RootElement), Canonical(SentDomain(server)));

    // Raw number text, properties in name order, without members that are null or an empty list.
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject()
            .Where(member => member.Value.ValueKind != JsonValueKind.Null
                && !(member.Value.ValueKind == JsonValueKind.Array && member.Value.GetArrayLength() == 0))
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .Select(member => $"{member.Name}:{Canonical(member.Value)}")) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText()
    };

    private static HonuaServerConsoleLayerFieldsOperation Operation(FieldsServer server) =>
        new(new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://server.example/"))));

    private sealed class FieldsServer(string fieldType, string? domain) : HttpMessageHandler
    {
        public bool RefuseUpdate { get; init; }

        public string? UpdateBody { get; private set; }

        private string Fields => $$$"""
            {"success":true,"data":{"layerId":7,"fields":[{"name":"score","type":"{{{fieldType}}}","alias":null,"hidden":false,"domain":{{{domain ?? "null"}}}}]}}
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get) return Json(HttpStatusCode.OK, Fields, "application/json");
            UpdateBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return RefuseUpdate
                ? Json(HttpStatusCode.BadRequest, $$"""{"title":"Bad Request","status":400,"detail":"{{RangeRefusal}}"}""", "application/problem+json")
                : Json(HttpStatusCode.OK, Fields, "application/json");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body, string mediaType) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
    }

    private static ConsoleCodedValueDomainChange ScoreCodes(IReadOnlyList<ConsoleCodedValue> codedValues) =>
        new() { FieldName = "score", DomainName = "score_codes", CodedValues = codedValues };
}
