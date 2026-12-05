using System.Text.Json;

namespace Honua.Console.Contracts;

// The status of a queued file import, as GET /api/v1/admin/import/jobs/{jobId} reports it.
public sealed record HonuaAdminImportJob
{
    public const string Queued = "Queued";
    public const string Processing = "Processing";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    private static readonly string[] StatusNames = [Queued, Processing, Completed, Failed, Cancelled];

    public string JobId { get; init; } = string.Empty;

    // honua-server writes the status as its enum ordinal; a name is accepted too.
    public JsonElement Status { get; init; }

    public int FeaturesProcessed { get; init; }

    public int? EstimatedTotalFeatures { get; init; }

    public string? TableName { get; init; }

    public string? PhysicalTableName { get; init; }

    public string? Schema { get; init; }

    public int? SourceSrid { get; init; }

    public int? StoredSrid { get; init; }

    public bool? Reprojected { get; init; }

    public string? ErrorMessage { get; init; }

    public string? ErrorCode { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? ReportUrl { get; init; }

    public string StatusName => Status.ValueKind switch
    {
        JsonValueKind.Number when Status.TryGetInt32(out var ordinal) && ordinal >= 0 && ordinal < StatusNames.Length => StatusNames[ordinal],
        JsonValueKind.String => StatusNames.FirstOrDefault(name => string.Equals(name, Status.GetString(), StringComparison.OrdinalIgnoreCase)) ?? string.Empty,
        _ => string.Empty
    };
}

public sealed partial class HonuaAdminOperateHttpClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminImportJob>> GetImportJobAsync(
        string jobId, string authorityBinding, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorityBinding);
        return _transport.SendAsync(new AdminEndpointCall<HonuaAdminImportJob>(
            () =>
            {
                var message = Request(HttpMethod.Get, $"/api/v1/admin/import/jobs/{Uri.EscapeDataString(jobId)}");
                message.Options.Set(ConsoleAuthorityRequestOptions.Expected, authorityBinding);
                return message;
            },
            "GET /api/v1/admin/import/jobs/{jobId}",
            new(AdminFailureMappings.AnyNonEmptyServerMessage, AdminResponseBodies.Json<HonuaAdminImportJob, HonuaAdminImportJob>(
                BareBody(AdminBodyRead.Buffered, "import job"),
                (body, context) => body is null || string.IsNullOrEmpty(body.StatusName)
                    ? context.Unsupported<HonuaAdminImportJob>("The server did not report the import job's status.")
                    : HonuaAdminEndpointResult<HonuaAdminImportJob>.FromData(body)))),
            cancellationToken);
    }
}
