using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Turns the server's background import job into what the import page shows.
public static class ConsoleFileImportJobProgress
{
    public const string CancelledState = "Cancelled";

    public static ConsoleFileImportResult From(ConsoleFileImportResult pending, HonuaAdminEndpointResult<HonuaAdminImportJob> read) =>
        read switch
        {
            { Data: { } job } => FromStatus(pending, job),
            { Issue.StatusCode: >= 400 and < 500 and not 408 and not 429 } =>
                ConsoleFileImportResult.Unverified(pending.TableName ?? string.Empty, pending.LoadMode),
            _ => pending with
            {
                Detail = $"The import job {pending.PendingJobId} is still being followed, but its status could not be read: {read.Issue?.Detail ?? "no status returned"}. Checking again shortly. Do not import the file again."
            }
        };

    private static ConsoleFileImportResult FromStatus(ConsoleFileImportResult pending, HonuaAdminImportJob job) => job.StatusName switch
    {
        HonuaAdminImportJob.Completed => Verified(Completed(job, pending.TableName) with { LoadMode = pending.LoadMode }, pending.ExpectedCoordinates),
        HonuaAdminImportJob.Failed when job.ErrorCode == HonuaAdminImportProblemCodes.TargetExists =>
            ConsoleFileImportResult.TargetExists(pending.TableName ?? string.Empty),
        HonuaAdminImportJob.Failed => new()
        {
            State = "Rejected",
            TableName = pending.TableName,
            Detail = job.ErrorMessage is { Length: > 0 } reason ? reason : "The background import failed and honua-server gave no reason."
        },
        HonuaAdminImportJob.Cancelled => new()
        {
            State = CancelledState,
            TableName = pending.TableName,
            Detail = $"The background import was cancelled. Table '{pending.TableName}' was not imported."
        },
        _ => pending with
        {
            Detail = $"honua-server is importing the file into table '{pending.TableName}' in a background job ({job.JobId}): {Features(job.FeaturesProcessed)} so far. " +
                "Keep this page open to follow it. Do not import the file again."
        }
    };

    // A queued import that chose coordinate systems is confirmed only by a receipt reporting exactly those.
    private static ConsoleFileImportResult Verified(ConsoleFileImportResult completed, ConsoleFileImportExpectation? expected) => expected switch
    {
        null => completed,
        _ when completed.SourceSrid is not > 0 || completed.StoredSrid is not > 0 || completed.Reprojected is null =>
            ConsoleFileImportResult.Unverified(completed.TableName ?? string.Empty, completed.LoadMode),
        _ when !expected.Matches(Reported(completed)) => completed with
        {
            Succeeded = false,
            State = ConsoleFileImportResult.CoordinateSystemMismatchState,
            Detail = expected.MismatchDetail(Reported(completed))
        },
        _ => completed
    };

    private static ConsoleFileImportReceiptCoordinates Reported(ConsoleFileImportResult completed) =>
        new() { SourceSrid = completed.SourceSrid, StoredSrid = completed.StoredSrid, Reprojected = completed.Reprojected };

    private static ConsoleFileImportResult Completed(HonuaAdminImportJob job, string? tableName) => new()
    {
        Succeeded = true,
        State = "Imported",
        Detail = $"Imported {Features(job.FeaturesProcessed)} in the background. Publish the table to make it a live layer.",
        TableName = job.TableName ?? tableName,
        PhysicalTableName = job.PhysicalTableName,
        Schema = job.Schema,
        FeatureCount = job.FeaturesProcessed,
        SourceSrid = job.SourceSrid,
        StoredSrid = job.StoredSrid,
        Reprojected = job.Reprojected,
        Warnings = job.Warnings,
        ReportId = ConsoleFileImportResult.ReportIdFrom(job.ReportUrl)
    };

    private static string Features(int count) => $"{count.ToString("N0", CultureInfo.InvariantCulture)} feature(s)";
}
