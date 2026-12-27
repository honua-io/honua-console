using System.Text.Json;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestFixtures;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ProposalParametersReviewTests
{
    private const int ProposalAccessValuesShown = 20;

    [Fact]
    public void ShortArgumentAfterALongOneIsShownWithoutOpeningAnything()
    {
        using var context = new BunitContext();
        var panel = Render(context, PublishMap(contentLength: 20_000));

        var values = panel.Find("[data-proposal-access-values]");
        Assert.Null(values.Closest("details"));
        Assert.Equal("arguments.visibility", values.QuerySelector("dt")!.TextContent);
        Assert.Equal("public", values.QuerySelector("dd")!.TextContent);
        Assert.Empty(panel.FindAll("[data-proposal-access-incomplete]"));
    }

    [Fact]
    public void ShortenedPreviewSaysSoAndTheCompleteParametersAreOneStepAway()
    {
        using var context = new BunitContext();
        var panel = Render(context, PublishMap(contentLength: 20_000));

        Assert.NotNull(panel.Find("[data-proposal-payload-shortened]"));
        Assert.DoesNotContain("Exact", panel.Find("[data-proposal-execution-payload]").TextContent, StringComparison.Ordinal);

        panel.Find("[data-proposal-show-parameters]").Click();

        var complete = panel.Find("[data-proposal-complete-parameters]").TextContent;
        Assert.Contains(LongText(20_000), complete, StringComparison.Ordinal);
        Assert.Contains("\"visibility\": \"public\"", complete, StringComparison.Ordinal);
        Assert.Contains("\"toolName\": \"honua_publish_map\"", complete, StringComparison.Ordinal);
    }

    [Fact]
    public void WholePreviewIsNotCalledShortened()
    {
        using var context = new BunitContext();
        var panel = Render(context, """{"targetId":"ecs-prod"}""");

        Assert.Empty(panel.FindAll("[data-proposal-payload-shortened]"));
        Assert.Empty(panel.FindAll("[data-proposal-access-values]"));
    }

    [Fact]
    public void VeryLargeParametersAreShownInPartsThatAddUpToTheWhole()
    {
        using var context = new BunitContext();
        var payload = PublishMap(contentLength: 240_000);
        var panel = Render(context, payload);

        panel.Find("[data-proposal-show-parameters]").Click();
        var shown = new List<string> { ShownPart(panel) };
        while (!panel.Find("[data-proposal-parameters-next]").HasAttribute("disabled"))
        {
            panel.Find("[data-proposal-parameters-next]").Click();
            shown.Add(ShownPart(panel));
        }

        Assert.True(shown.Count > 1);
        Assert.All(shown, part => Assert.True(part.Length <= 50_000, $"part was {part.Length} characters"));
        Assert.Equal(Parameters(payload).LayOutComplete(), string.Concat(shown));
    }

    [Fact]
    public void ManyShortValuesDoNotMakeThePreviewLong()
    {
        var parameters = Parameters(JsonSerializer.Serialize(new { items = Enumerable.Range(0, 50_000) }));

        Assert.True(parameters.PreviewIsShortened);
        Assert.True(parameters.Preview.Length < ProposalParameters.PreviewLimit + 100);
        Assert.Contains("49999", parameters.LayOutComplete(), StringComparison.Ordinal);
    }

    [Fact]
    public void ParametersAreRenderedAsText()
    {
        using var context = new BunitContext();
        var panel = Render(context, ToolCall("""{"title":"<img src=x>","visibility":"<b id=markup>public</b>"}"""));

        panel.Find("[data-proposal-show-parameters]").Click();

        Assert.Empty(panel.FindAll("img, #markup"));
        Assert.Contains("<img src=x>", panel.Find("[data-proposal-complete-parameters]").TextContent, StringComparison.Ordinal);
        Assert.Equal("<b id=markup>public</b>", panel.Find("[data-proposal-access-values] dd").TextContent);
    }

    [Fact]
    public void ServerRedactionStaysAndWithheldArgumentsAreReported()
    {
        using var context = new BunitContext();
        var panel = Render(context, """{"toolName":"honua_publish_map","arguments":"[REDACTED]"}""");

        Assert.Contains("cannot show", panel.Find("[data-proposal-arguments-withheld]").TextContent, StringComparison.Ordinal);
        Assert.Empty(panel.FindAll("[data-proposal-access-incomplete]"));
        panel.Find("[data-proposal-show-parameters]").Click();
        Assert.Contains("\"arguments\": \"[REDACTED]\"", panel.Find("[data-proposal-complete-parameters]").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("admin.layer.popup-info.set")]
    [InlineData("admin.layer.drawing-info.set")]
    [InlineData("admin.layer.style.import-sld")]
    [InlineData("admin.license.upload")]
    public void RedactedParameterBodyIsReportedAsWithheld(string operationId)
    {
        using var context = new BunitContext();
        var panel = Render(context, """{"parameters":{"body":"[REDACTED]"}}""", operationId);

        Assert.Contains("cannot show", panel.Find("[data-proposal-arguments-withheld]").TextContent, StringComparison.Ordinal);
        Assert.Empty(panel.FindAll("[data-proposal-access-incomplete]"));
        panel.Find("[data-proposal-show-parameters]").Click();
        Assert.Contains("\"body\": \"[REDACTED]\"", panel.Find("[data-proposal-complete-parameters]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void NonJsonParameterBodyIsNotFlaggedAsWithheldOrPartial()
    {
        var access = Parameters("""{"parameters":{"body":"<StyledLayerDescriptor/>"}}""").Access;

        Assert.Equal(ProposalAccessCoverage.Listed, access.Coverage);
    }

    [Theory]
    [InlineData("""{"visibility":"private","visibility":"public"}""", "arguments.visibility=private|arguments.visibility=public")]
    [InlineData("""{"Visibility":"public"}""", "arguments.Visibility=public")]
    [InlineData("""{"accessPolicy":{"allowedRoles":[],"level":"open"}}""", "arguments.accessPolicy.allowedRoles=[]|arguments.accessPolicy.level=open")]
    [InlineData("""{"services":[{"allowAnonymous":true}]}""", "arguments.services[0].allowAnonymous=true")]
    [InlineData("""{"services":["{\"allowAnonymous\":true}"]}""", "arguments.services[0].allowAnonymous=true")]
    [InlineData("""{"features":{"allowAnonymous":true},"accessPolicy":{}}""", "arguments.accessPolicy={}|arguments.features.allowAnonymous=true")]
    [InlineData("""{"permissions":["*"],"scopes":["admin"]}""", "arguments.permissions=[\"*\"]|arguments.scopes=[\"admin\"]")]
    [InlineData("""{"contentPayload":{"visibility":"private"},"visibility":"public"}""", "arguments.visibility=public|arguments.contentPayload.visibility=private")]
    [InlineData("""{"contentPayload":{"layers":[{"layout":{"visibility":"none"}}]},"publicationId":"p1"}""", "")]
    [InlineData("{\"visibility\":\"pub\u202Elic\"}", "arguments.visibility=pub\\u202Elic")]
    public void AccessValuesAreFoundInTheArguments(string arguments, string expected)
    {
        var access = Parameters(ToolCall(arguments)).Access;

        Assert.Equal(expected, string.Join('|', access.Values.Select(value => $"{value.Path}={value.Value}")));
        Assert.Equal(ProposalAccessCoverage.Listed, access.Coverage);
    }

    [Fact]
    public void MoreAccessValuesThanTheListHoldsAreReported()
    {
        var content = Enumerable.Range(0, 100).Select(_ => new { access = "private" });
        var access = Parameters(ToolCall(JsonSerializer.Serialize(new { content, visibility = "public" }))).Access;

        Assert.Equal("public", access.Values[0].Value);
        Assert.Equal(ProposalAccessValuesShown, access.Values.Count);
        Assert.Equal(ProposalAccessCoverage.Partial, access.Coverage);
    }

    [Fact]
    public void ContentTooLargeToSearchIsReportedAndTheCallsOwnValueStillShown()
    {
        var content = Enumerable.Range(0, 20_000).Select(_ => "{");
        var access = Parameters(ToolCall(JsonSerializer.Serialize(new { content = content.Select(text => new { text }), visibility = "public" }))).Access;

        Assert.Equal("arguments.visibility", Assert.Single(access.Values).Path);
        Assert.Equal(ProposalAccessCoverage.Partial, access.Coverage);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"title":"\ud800","visibility":"public"}""")]
    [InlineData("{\"arguments\":\"{\\\"title\\\":\\\"\\\\ud800\\\",\\\"visibility\\\":\\\"public\\\"}\"}")]
    public void ParametersThatCannotBeLaidOutAreShownAsReceived(string payload)
    {
        var parameters = Parameters(payload);

        Assert.Equal(payload, parameters.LayOutComplete());
        Assert.False(string.IsNullOrWhiteSpace(parameters.Preview));
    }

    private static string ShownPart(IRenderedComponent<ProposalApprovalPanel> panel) =>
        panel.Find("[data-proposal-complete-parameters]").TextContent;

    private static string LongText(int length) => string.Concat(Enumerable.Range(0, length / 5).Select(index => $"{index % 10_000:D4} "));

    private static string PublishMap(int contentLength) =>
        ToolCall(JsonSerializer.Serialize(new { title = "Parks", contentPayload = LongText(contentLength), visibility = "public" }));

    private static string ToolCall(string arguments) =>
        JsonSerializer.Serialize(new { toolName = "honua_publish_map", arguments });

    private static ProposalParameters Parameters(string payload) =>
        ProposalParameters.From(JsonSerializer.SerializeToElement(payload))!;

    private static IRenderedComponent<ProposalApprovalPanel> Render(BunitContext context, string payload, string operationId = "agent.tool-call")
    {
        var wire = new ProposalDetailWire
        {
            ProposalId = "proposal-map",
            Kind = "ServicePublish",
            Status = "AwaitingApproval",
            OperationId = operationId,
            Summary = "Publish hosted map \"Parks\".",
            RiskLevel = "Medium",
            ExecutionPayload = JsonSerializer.SerializeToElement(payload),
        };
        context.Services.AddSingleton<IConsoleProposalsClient>(new ReceiptProposalClient { Detail = HttpConsoleProposalsClient.MapDetail(wire) });
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var panel = context.Render<ProposalApprovalPanel>(parameters => parameters.Add(p => p.ProposalId, wire.ProposalId));
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-proposal-execution-payload]")));
        return panel;
    }
}
