using System.Globalization;
using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public enum ConsoleActivityActorFilter
{
    Any,
    Person,
    Agent,
    ApiKey,
    System,
}

public sealed record ConsoleActivityFeedQuery(ConsoleActivityActorFilter Actor, string? Cursor = null);

public sealed record ConsoleActivityFeedPage(IReadOnlyList<ObservabilityAuditRecordResponse> Items, string? NextCursor);

public sealed record ConsoleActivityActor(string Name, string Channel, string Kind)
{
    public string? Subject { get; init; }
}

public static class ConsoleActivityPresentation
{
    public const int PageSize = 25;

    public const string ChangeEventTypes = "AdminAction,ConfigChange,DataDelete";

    private const string ProposalResource = "operation_proposal";

    private const string GenericAdminResource = "admin";

    private static readonly HashSet<string> RoutePrefixSegments = new(StringComparer.OrdinalIgnoreCase) { "api", "v1", "v2", "admin" };

    public static string QueryString(ConsoleActivityFeedQuery query)
    {
        var parts = new List<string> { $"eventType={ChangeEventTypes}", $"pageSize={PageSize}" };
        var actorType = query.Actor switch
        {
            ConsoleActivityActorFilter.Person => "UserId",
            ConsoleActivityActorFilter.ApiKey => "ApiKey",
            ConsoleActivityActorFilter.System => "System",
            _ => null,
        };
        if (actorType is not null) parts.Add($"actorType={actorType}");
        var hasAgent = query.Actor switch
        {
            ConsoleActivityActorFilter.Agent => "true",
            ConsoleActivityActorFilter.Person or ConsoleActivityActorFilter.ApiKey or ConsoleActivityActorFilter.System => "false",
            _ => null,
        };
        if (hasAgent is not null) parts.Add($"hasAgent={hasAgent}");
        if (!string.IsNullOrWhiteSpace(query.Cursor)) parts.Add($"cursor={Uri.EscapeDataString(query.Cursor)}");
        return "?" + string.Join('&', parts);
    }

    public static IReadOnlyList<ObservabilityAuditRecordResponse> Visible(
        IReadOnlyList<ObservabilityAuditRecordResponse> items, ConsoleActivityActorFilter filter) =>
        filter == ConsoleActivityActorFilter.Any
            ? items
            : items.Where(item => ClassifyActor(item) == filter).ToArray();

    private static ConsoleActivityActorFilter ClassifyActor(ObservabilityAuditRecordResponse row) =>
        Clean(row.ActorAgent) is not null ? ConsoleActivityActorFilter.Agent : row.ActorType switch
        {
            "UserId" => ConsoleActivityActorFilter.Person,
            "ApiKey" => ConsoleActivityActorFilter.ApiKey,
            "System" => ConsoleActivityActorFilter.System,
            _ => ConsoleActivityActorFilter.Any,
        };

    public static ConsoleActivityActor Actor(ObservabilityAuditRecordResponse row)
    {
        var actor = Clean(row.Actor);
        if (Clean(row.ActorAgent) is { } agent)
        {
            var channel = row.ActorType switch
            {
                "ApiKey" => "Agent · API key",
                "UserId" when actor is not null && !string.Equals(actor, agent, StringComparison.OrdinalIgnoreCase) =>
                    $"Agent · on behalf of {actor}",
                _ => "Agent",
            };
            return new(agent, channel, "agent");
        }
        var subject = actor is null ? null : Uri.UnescapeDataString(actor);
        var principal = DetailText(row, "actorName") ?? subject ?? "Not reported";
        return ClassifyActor(row) switch
        {
            ConsoleActivityActorFilter.ApiKey => new("API key", principal, "key"),
            ConsoleActivityActorFilter.System => new(principal, "System", "system"),
            _ when row.ActorType == "Anonymous" => new("Anonymous", "Not signed in", "person"),
            _ => new(principal, "Person", "person") { Subject = subject },
        };
    }

    public static string ActionText(ObservabilityAuditRecordResponse row) => row.Action switch
    {
        "import.started" => "Started an import",
        "import.completed" => "Imported",
        "import.failed" => "Import failed",
        "import.cancelled" => "Cancelled an import",
        "layer.published" => "Published",
        "admin.delete" when IsGenericAdmin(row) => "Deleted",
        _ when IsGenericAdmin(row) => "Changed",
        _ => Humanize(row.Action),
    };

    public static string Humanize(string? value)
    {
        var words = (Clean(value) ?? "Not reported").Replace('.', ' ').Replace('_', ' ');
        return char.ToUpper(words[0], CultureInfo.InvariantCulture) + words[1..];
    }

    public static string Range(int pagesBefore, int shown) => shown switch
    {
        0 => $"No changes on page {pagesBefore + 1}",
        1 => $"1 change on page {pagesBefore + 1}, newest first",
        _ => $"{shown} changes on page {pagesBefore + 1}, newest first",
    };

    public static string What(ObservabilityAuditRecordResponse row)
    {
        if (IsGenericAdmin(row)) return RouteResource(row.ResourceId);
        if (row.Action.StartsWith("import.", StringComparison.Ordinal) && DetailText(row, "fileName") is { } file)
            return ImportSummary(row, file);
        return Clean(row.ResourceId) is { } id ? $"{Humanize(row.ResourceType)} {id}" : Humanize(row.ResourceType);
    }

    private static string ImportSummary(ObservabilityAuditRecordResponse row, string file)
    {
        var target = DetailText(row, "dataset") ?? Clean(row.ResourceId);
        var into = target is null ? file : $"{file} into {target}";
        return row.Action == "import.completed"
            ? $"{into}: {DetailText(row, "rowsStored") ?? "0"} stored, {DetailText(row, "rowsRejected") ?? "0"} rejected"
            : into;
    }

    private static bool IsGenericAdmin(ObservabilityAuditRecordResponse row) =>
        string.Equals(row.ResourceType, GenericAdminResource, StringComparison.Ordinal);

    private static string RouteResource(string? route)
    {
        var words = (Clean(route) ?? string.Empty).Split('?')[0]
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => !RoutePrefixSegments.Contains(segment) && !IsIdentifierSegment(segment))
            .Select(segment => segment.Replace('-', ' ').Replace('_', ' '));
        var text = string.Join(' ', words);
        return text.Length == 0 ? "Server settings" : Humanize(text);
    }

    private static bool IsIdentifierSegment(string segment) =>
        segment.StartsWith('{') || segment.Any(char.IsDigit) || Guid.TryParse(segment, out _);

    private static string? DetailText(ObservabilityAuditRecordResponse row, string key)
    {
        if (string.IsNullOrWhiteSpace(row.Details)) return null;
        try
        {
            using var details = JsonDocument.Parse(row.Details);
            return details.RootElement.ValueKind == JsonValueKind.Object && details.RootElement.TryGetProperty(key, out var value)
                ? Clean(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool HasWarning(ObservabilityAuditRecordResponse row) =>
        !string.Equals(row.Outcome, "Success", StringComparison.OrdinalIgnoreCase) &&
        row is not { Action: "operation.rejected", Outcome: "Denied" };

    public static (string Href, string Label)? Reference(ObservabilityAuditRecordResponse row) =>
        ImportReportId(row) is { } reportId
            ? (ImportReportPresentation.ReportRoute(reportId).TrimStart('/'), "import report")
            : RecordReference(row);

    private static string? ImportReportId(ObservabilityAuditRecordResponse row) =>
        row.Action.StartsWith("import.", StringComparison.Ordinal) ? DetailText(row, "reportId") : null;

    private static (string Href, string Label)? RecordReference(ObservabilityAuditRecordResponse row) =>
        (row.ResourceType, Clean(row.ResourceId), Clean(row.CorrelationId)) switch
        {
            (ProposalResource, { } proposal, _) => (CorrelationIdRoutes.Resolve(CorrelationIdKind.ProposalId, proposal) + "&source=serving", "proposal"),
            (_, _, { } correlation) => (CorrelationIdRoutes.Resolve(CorrelationIdKind.CorrelationId, correlation), "related events"),
            _ => null,
        };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
