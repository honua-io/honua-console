using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed class EsriContentImportParsersTests
{
    private readonly EsriContentImportParser _facade = new();
    private readonly EsriWebMapImportParser _webMapParser = new();
    private readonly EsriDashboardImportParser _dashboardParser = new();
    private readonly EsriStoryMapImportParser _storyMapParser = new();
    private readonly EsriInstantAppImportParser _instantAppParser = new();
    private readonly EsriNotebookImportParser _notebookParser = new();

    [Fact]
    public void Facade_MatchesIndividualParsers_OnBundledSamples()
    {
        AssertOutcomesEqual(
            _facade.ParseWebMap(EsriImportSampleDocuments.WebMap, EsriImportSampleDocuments.WebMapFileName),
            _webMapParser.Parse(EsriImportSampleDocuments.WebMap, EsriImportSampleDocuments.WebMapFileName));

        AssertOutcomesEqual(
            _facade.ParseDashboard(EsriImportSampleDocuments.Dashboard, EsriImportSampleDocuments.DashboardFileName),
            _dashboardParser.Parse(EsriImportSampleDocuments.Dashboard, EsriImportSampleDocuments.DashboardFileName));

        AssertOutcomesEqual(
            _facade.ParseStoryMap(EsriImportSampleDocuments.StoryMap, EsriImportSampleDocuments.StoryMapFileName),
            _storyMapParser.Parse(EsriImportSampleDocuments.StoryMap, EsriImportSampleDocuments.StoryMapFileName));

        AssertOutcomesEqual(
            _facade.ParseInstantApp(EsriImportSampleDocuments.InstantApp, EsriImportSampleDocuments.InstantAppFileName),
            _instantAppParser.Parse(EsriImportSampleDocuments.InstantApp, EsriImportSampleDocuments.InstantAppFileName));

        AssertOutcomesEqual(
            _facade.ParseNotebook(EsriImportSampleDocuments.Notebook, EsriImportSampleDocuments.NotebookFileName),
            _notebookParser.Parse(EsriImportSampleDocuments.Notebook, EsriImportSampleDocuments.NotebookFileName));
    }

    [Fact]
    public void WebMapParser_EmptyAndNonObject_ReturnFailures()
    {
        Assert.False(_webMapParser.Parse("   ").Succeeded);
        var nonObject = _webMapParser.Parse("[1, 2, 3]");
        Assert.False(nonObject.Succeeded);
        Assert.Contains("JSON object", nonObject.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WebMapParser_ClassifiesTileLabelExpressionAndItemTitleFallback()
    {
        const string json = """
        {
          "item": { "title": "City  Roads" },
          "operationalLayers": [
            { "id": "bg", "title": "Imagery", "layerType": "ArcGISTiledMapServiceLayer" },
            { "id": "roads", "title": "Main Roads", "layerType": "ArcGISFeatureLayer", "itemId": "abc123",
              "layerDefinition": { "drawingInfo": { "labelingInfo": [ { "labelExpressionInfo": { "expression": "$feature.NAME" } } ] } } }
          ],
          "widgets": [ { "type": "Legend" } ]
        }
        """;

        var outcome = _webMapParser.Parse(json);

        Assert.True(outcome.Succeeded, outcome.Error);
        var result = outcome.Result!;
        Assert.Equal("city-roads", result.SuggestedName);
        Assert.Equal("web-map.json", result.SourceFile);

        var bg = result.Rows.Single(r => r.SourceName == "Imagery");
        Assert.Equal(ImportFidelity.Clean, bg.Fidelity);
        Assert.Equal("basemap/imagery", bg.TargetName);
        Assert.Equal("remote tiles", bg.BoundResource);

        var roads = result.Rows.Single(r => r.SourceName == "Main Roads");
        Assert.Equal(ImportFidelity.Degrade, roads.Fidelity);
        Assert.Equal("main-roads/line", roads.TargetName);

        Assert.Contains(result.Rows, r => r.SourceName == "Legend" && r.SourceType == "Widget" && r.Fidelity == ImportFidelity.Drop);
        Assert.Contains(result.CarryOver, c => c.Label == "1 widgets dropped" && !c.Carried);
    }

    [Fact]
    public void DashboardParser_EmptyAndUnsupportedElements_Handled()
    {
        Assert.False(_dashboardParser.Parse("").Succeeded);
        Assert.False(_dashboardParser.Parse("{}").Succeeded);

        const string json = """
        {
          "item": { "title": "Ops Overview" },
          "widgets": [
            { "type": "serialChart", "name": "Trend", "dataSource": "events" },
            { "type": "pieChart", "caption": "Mix" },
            { "type": "list", "id": "rows" },
            { "type": "map", "name": "Locator" },
            { "type": "embeddedContent", "name": "External" },
            { "type": "customGauge", "name": "Custom" }
          ]
        }
        """;

        var outcome = _dashboardParser.Parse(json);

        Assert.True(outcome.Succeeded, outcome.Error);
        var result = outcome.Result!;
        Assert.Equal("ops-overview", result.SuggestedName);
        Assert.Equal("dashboard.json", result.SourceFile);
        Assert.Equal("events", result.Rows.Single(r => r.SourceName == "Trend").BoundResource);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "Mix").Fidelity);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "rows").Fidelity);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "Locator").Fidelity);
        Assert.Equal(ImportFidelity.Drop, result.Rows.Single(r => r.SourceName == "External").Fidelity);
        Assert.Equal(ImportFidelity.Drop, result.Rows.Single(r => r.SourceName == "Custom").Fidelity);
        Assert.Contains("2 unsupported widgets", result.IntakeSummary);
    }

    [Fact]
    public void StoryMapParser_SectionsFallbackAndConfigTitle()
    {
        Assert.False(_storyMapParser.Parse(" ").Succeeded);
        Assert.False(_storyMapParser.Parse("{}").Succeeded);

        const string json = """
        {
          "config": { "title": "Field Brief" },
          "sections": [
            { "block": "text", "title": "Intro" },
            { "type": "sidecar", "name": "Walkthrough" },
            { "type": "gallery", "title": "Photos" },
            { "type": "image", "title": "Snapshot" },
            { "type": "callout" }
          ]
        }
        """;

        var outcome = _storyMapParser.Parse(json);

        Assert.True(outcome.Succeeded, outcome.Error);
        var result = outcome.Result!;
        Assert.Equal("field-brief", result.SuggestedName);
        Assert.Equal("storymap-export.json", result.SourceFile);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "Intro").Fidelity);
        Assert.Equal(ImportFidelity.Degrade, result.Rows.Single(r => r.SourceName == "Walkthrough").Fidelity);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "Photos").Fidelity);
        Assert.Equal(ImportFidelity.Clean, result.Rows.Single(r => r.SourceName == "Snapshot").Fidelity);
        Assert.Equal("Callout", result.Rows.Single(r => r.SourceType == "callout").SourceName);
        Assert.Equal(ImportFidelity.Degrade, result.Rows.Single(r => r.SourceType == "callout").Fidelity);
    }

    [Fact]
    public void InstantAppParser_ConfigFallbackGroupAndCapabilityTruthiness()
    {
        Assert.False(_instantAppParser.Parse("").Succeeded);
        Assert.False(_instantAppParser.Parse("42").Succeeded);

        const string json = """
        {
          "config": {
            "group": "grp-7",
            "title": "Parcel Gallery",
            "search": "enabled",
            "legend": [],
            "scalebar": 1,
            "measure": 0,
            "layerList": { "open": true },
            "customUrlParam": true
          }
        }
        """;

        var outcome = _instantAppParser.Parse(json);

        Assert.True(outcome.Succeeded, outcome.Error);
        var result = outcome.Result!;
        Assert.Equal("parcel-gallery", result.SuggestedName);
        Assert.Equal("instant-app.json", result.SourceFile);

        var group = result.Rows.Single(r => r.SourceType == "group");
        Assert.Equal(ImportFidelity.Manual, group.Fidelity);
        Assert.Equal("grp-7", group.BoundResource);

        Assert.Contains(result.Rows, r => r.SourceName == "Search");
        Assert.DoesNotContain(result.Rows, r => r.SourceName == "Legend");
        Assert.Contains(result.Rows, r => r.SourceName == "Scale bar");
        Assert.DoesNotContain(result.Rows, r => r.SourceName == "Measure");
        Assert.Contains(result.Rows, r => r.SourceName == "Layer list");
        Assert.Contains(result.Rows, r => r.SourceName == "Custom URL params" && r.Fidelity == ImportFidelity.Drop);
        Assert.Contains("1 unsupported", result.IntakeSummary);
    }

    private const string NotebookStringSourceSample = """
        {
          "cells": [
            {
              "cell_type": "code",
              "metadata": { "tags": ["parameters"] },
              "source": "# comment\nregion = 'north'\n1bad = 2\nif a == b:\n    pass\nlimit = 10\n"
            }
          ],
          "metadata": {
            "esriNotebook": {
              "title": "Nightly Check",
              "runtime": "Standard Python",
              "schedule": "0 3 * * *"
            }
          }
        }
        """;

    [Fact]
    public void NotebookParser_StringSourceNestedScheduleAndParameterFiltering()
    {
        Assert.False(_notebookParser.Parse("").Succeeded);
        Assert.False(_notebookParser.Parse("[]").Succeeded);
        Assert.False(_notebookParser.Parse("""{ "cells": [] }""").Succeeded);

        var outcome = _notebookParser.Parse(NotebookStringSourceSample, "check.ipynb");

        Assert.True(outcome.Succeeded, outcome.Error);
        var result = outcome.Result!;
        Assert.Equal("nightly-check", result.SuggestedName);
        Assert.Contains("hosted Python runtime", result.SourceLabel, StringComparison.Ordinal);

        var paramNames = result.Rows
            .Where(r => r.SourceType == "parameter (tagged cell)")
            .Select(r => r.SourceName)
            .ToArray();
        Assert.Equal(["region", "limit"], paramNames);

        var schedule = result.Rows.Single(r => r.SourceType == "schedule");
        Assert.Equal("0 3 * * *", schedule.BoundResource);
    }

    private static void AssertOutcomesEqual(EsriParseOutcome expected, EsriParseOutcome actual)
    {
        Assert.Equal(expected.Succeeded, actual.Succeeded);
        Assert.Equal(expected.Error, actual.Error);

        var expectedResult = expected.Result!;
        var actualResult = actual.Result!;
        Assert.Equal(expectedResult.Kind, actualResult.Kind);
        Assert.Equal(expectedResult.SourceLabel, actualResult.SourceLabel);
        Assert.Equal(expectedResult.SourceFile, actualResult.SourceFile);
        Assert.Equal(expectedResult.TargetSchema, actualResult.TargetSchema);
        Assert.Equal(expectedResult.SuggestedName, actualResult.SuggestedName);
        Assert.Equal(expectedResult.IntakeSummary, actualResult.IntakeSummary);
        Assert.Equal(expectedResult.Rows, actualResult.Rows);
        Assert.Equal(expectedResult.CarryOver, actualResult.CarryOver);
    }
}
