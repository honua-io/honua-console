using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Facade delegating each source content format to its focused parser class.
public sealed class EsriContentImportParser
{
    private static readonly EsriWebMapImportParser WebMapParser = new();
    private static readonly EsriDashboardImportParser DashboardParser = new();
    private static readonly EsriStoryMapImportParser StoryMapParser = new();
    private static readonly EsriInstantAppImportParser InstantAppParser = new();
    private static readonly EsriNotebookImportParser NotebookParser = new();

    public EsriParseOutcome ParseWebMap(string json, string? fileName = null) =>
        WebMapParser.Parse(json, fileName);

    public EsriParseOutcome ParseDashboard(string json, string? fileName = null) =>
        DashboardParser.Parse(json, fileName);

    public EsriParseOutcome ParseStoryMap(string json, string? sourceLabel = null) =>
        StoryMapParser.Parse(json, sourceLabel);

    public EsriParseOutcome ParseInstantApp(string json, string? fileName = null) =>
        InstantAppParser.Parse(json, fileName);

    public EsriParseOutcome ParseNotebook(string json, string? fileName = null) =>
        NotebookParser.Parse(json, fileName);
}
