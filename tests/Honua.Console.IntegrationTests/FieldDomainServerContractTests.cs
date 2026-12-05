using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Contracts;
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
            RangeMin = 0,
            RangeMax = 100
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
