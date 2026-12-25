using System.Net;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class SensorThingsPageTruthTests
{
    private const string NoStreams = """{ "@iot.count": 0, "value": [] }""";

    [Fact]
    public void ThingsAfterTheFirstPageAreReadOnRequest()
    {
        using var context = Context(path => path.Contains("Datastreams", StringComparison.Ordinal) ? Json(NoStreams)
            : path.Contains("$skip=0", StringComparison.Ordinal) ? Json(Things("\"@iot.count\": 3,", 1, 2))
            : path.Contains("$skip=2", StringComparison.Ordinal) ? Json(Things("\"@iot.count\": 3,", 3))
            : Refusal());
        var page = context.Render<OperateSensorThingsPage>();
        Assert.Contains("Showing 2 of 3.", page.WaitForElement("[data-sensorthings-progress=things]").TextContent, StringComparison.Ordinal);

        page.Find("[data-sensorthings-progress=things] button").Click();

        page.WaitForAssertion(() => Assert.Equal(["1", "2", "3"], page.FindAll("[data-thing-id]").Select(row => row.GetAttribute("data-thing-id"))));
        Assert.Empty(page.FindAll("[data-sensorthings-progress=things]"));
    }

    [Fact]
    public void RowsAlreadyReadStayWhenAPageCannotBeRead()
    {
        using var context = Context(path => path.Contains("Datastreams", StringComparison.Ordinal) ? Json(NoStreams)
            : path.Contains("$skip=0", StringComparison.Ordinal) ? Json(Things("\"@iot.nextLink\": \"https://server.example/next\",", 1, 2))
            : Refusal());
        var page = context.Render<OperateSensorThingsPage>();
        Assert.Contains("Showing the first 2.", page.WaitForElement("[data-sensorthings-progress=things]").TextContent, StringComparison.Ordinal);

        page.Find("[data-sensorthings-progress=things] button").Click();

        Assert.StartsWith("More things could not be read.", page.WaitForElement("[data-sensorthings-page-failure]").TextContent, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("[data-thing-id]").Count);
    }

    [Fact]
    public void AnAnswerWithoutAListIsNotShownAsEmpty()
    {
        using var context = Context(_ => Json("{}"));

        var page = context.Render<OperateSensorThingsPage>();

        page.WaitForAssertion(() => Assert.Contains("unreadable response", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("No Things listed", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultsAreShownWithAllTheirDigits()
    {
        using var context = Context(path => path.Contains("/Observations", StringComparison.Ordinal)
            ? Json(Observations("0.00012", "0.00034", "21.98765"))
            : path.Contains("Datastreams(7)", StringComparison.Ordinal) ? Refusal() : Json(NoStreams));

        var page = context.Render<OperateSensorThingsPage>(parameters => parameters.Add(p => p.DatastreamId, 7));

        page.WaitForAssertion(() => Assert.Equal(["0.00012", "0.00034", "21.98765"],
            page.FindAll("[data-sensorthings-observations-table] td:last-child").Select(cell => cell.TextContent)));
        Assert.Contains("min 0.00012 · max 21.98765", page.Find("[data-timeseries-caption]").TextContent, StringComparison.Ordinal);
        Assert.NotNull(page.Find("[data-series-without-datastream]"));
    }

    [Fact]
    public void VerySmallResultsAreNotDrawnAsAFlatLine()
    {
        using var context = new BunitContext();
        var start = DateTimeOffset.UnixEpoch;

        var chart = context.Render<SensorThingsTimeSeriesChart>(parameters => parameters
            .Add(c => c.Series, new(7, "Flux", "A", [new(start, 1e-12), new(start.AddHours(1), 2e-12)])));

        Assert.Equal("8,208 632,12", chart.Find("[data-timeseries-line]").GetAttribute("points"));
    }

    [Theory]
    [InlineData("None of the observations of this datastream has a numeric result and a time to chart.", "\"open\"", "\"shut\"")]
    [InlineData("No observations to chart for this datastream yet.")]
    public void AnEmptyChartSaysWhetherThereAreObservations(string expected, params string[] results)
    {
        using var context = Context(path => Json(path.Contains("/Observations", StringComparison.Ordinal) ? Observations(results) : NoStreams));

        var page = context.Render<OperateSensorThingsPage>(parameters => parameters.Add(p => p.DatastreamId, 7));

        Assert.Equal(expected, page.WaitForElement("[data-timeseries-empty]").TextContent.Trim());
    }

    [Fact]
    public void TheCaptionCountsObservationsWithoutANumber()
    {
        using var context = Context(path => Json(path.Contains("/Observations", StringComparison.Ordinal) ? Observations("1", "null", "\"shut\"") : NoStreams));

        var page = context.Render<OperateSensorThingsPage>(parameters => parameters.Add(p => p.DatastreamId, 7));

        Assert.StartsWith("2 more", page.WaitForElement("[data-timeseries-omitted]").TextContent, StringComparison.Ordinal);
    }

    private static string Things(string members, params int[] ids) =>
        $$"""{ {{members}} "value": [ {{string.Join(", ", ids.Select(id => $$"""{ "@iot.id": {{id}}, "name": "Thing {{id}}" }"""))}} ] }""";

    private static string Observations(params string[] results) =>
        $$"""{ "@iot.count": {{results.Length}}, "value": [ {{string.Join(", ", results.Select((result, index) =>
            $$"""{ "@iot.id": {{index}}, "phenomenonTime": "2026-01-01T0{{index}}:00:00Z", "result": {{result}} }"""))}} ] }""";

    private static HttpResponseMessage Json(string body) => ScriptedHttpHandler.Response(HttpStatusCode.OK, body);

    private static HttpResponseMessage Refusal() => ScriptedHttpHandler.Response(HttpStatusCode.InternalServerError, "{}");

    private static BunitContext Context(Func<string, HttpResponseMessage> answer)
    {
        var context = new BunitContext();
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IConsoleSensorThingsClient>(new HttpConsoleSensorThingsClient(
            new HttpClient(new DelegateHttpHandler((request, _) => Task.FromResult(answer(Uri.UnescapeDataString(request.RequestUri!.PathAndQuery))))),
            LiveServerProfiles.Create(),
            new InMemoryConsoleAccountSessionStore()));
        return context;
    }
}
