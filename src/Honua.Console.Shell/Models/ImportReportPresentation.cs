using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

public static class ImportReportPresentation
{
    public static string ReportRoute(string reportId) => $"/operate/data/imports/{Uri.EscapeDataString(reportId)}";

    public static string Outcome(string outcome) => outcome switch
    {
        "running" => "Running",
        "succeeded" => "Succeeded",
        "succeeded-with-issues" => "Succeeded with issues",
        "failed" => "Failed",
        "cancelled" => "Cancelled",
        _ => string.IsNullOrWhiteSpace(outcome) ? "Unknown" : outcome
    };

    public static string OutcomeClass(string outcome) => outcome switch
    {
        "failed" => "console-status console-status-danger",
        "succeeded-with-issues" => "console-status console-status-warning",
        _ => "console-status"
    };

    // "invalid-geometry" reads as "Invalid geometry".
    public static string Category(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return "—";
        var words = category.Replace('-', ' ');
        return char.ToUpper(words[0], CultureInfo.InvariantCulture) + words[1..];
    }

    public static string Count(long? value) => value?.ToString("N0", CultureInfo.InvariantCulture) ?? "—";

    public static string DatasetName(HonuaImportDataset dataset) =>
        string.IsNullOrWhiteSpace(dataset.Table) ? dataset.PhysicalTable ?? "the Dataset" : dataset.Table;

    // A server without import reports answers 404; the surface then stays out of the way.
    public static bool IsMissingRoute(HonuaAdminEndpointIssue? issue) => issue?.StatusCode == 404;

    public static bool IsForbidden(HonuaAdminEndpointIssue? issue) => issue?.StatusCode is 401 or 403;

    public static OperateSectionStatus SectionStatus(HonuaAdminEndpointIssue? issue) =>
        IsForbidden(issue) ? OperateSectionStatus.Forbidden : OperateSectionStatus.Unavailable;
}
