using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleServiceImportOperation : IConsoleServiceImportOperation
{
    private const string FullFidelityVerdict = "full-fidelity";

    private readonly IHonuaAdminOperateClient _client;

    public HonuaServerConsoleServiceImportOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<ConsoleServiceImportResult> DiscoverAsync(
        string serviceUrl,
        ConsoleServiceImportAuth? auth = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceUrl);

        var credentials = MapCredentials(auth);
        var result = await _client.DiscoverExternalServiceAsync(serviceUrl, credentials, cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } discovery && !string.IsNullOrWhiteSpace(discovery.ServiceType))
        {
            var services = MapServices(discovery);
            var layers = services.SelectMany(service => service.Layers).ToArray();
            var detail = discovery.IsCatalog
                ? $"Discovered a catalog with {services.Count} importable service(s) and {layers.Length} layer(s)."
                : $"Discovered a {discovery.ServiceType} ('{discovery.ServiceName}') with {layers.Length} importable layer(s).";

            return new ConsoleServiceImportResult
            {
                Succeeded = true,
                State = "Discovered",
                Detail = detail,
                ServiceType = discovery.ServiceType,
                ServiceName = discovery.ServiceName,
                Srid = discovery.Srid,
                IsCatalog = discovery.IsCatalog,
                Services = services,
                Layers = layers,
                Warnings = discovery.Warnings ?? [],
            };
        }

        var issue = result.Issue;
        return new ConsoleServiceImportResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server could not discover the service.",
        };
    }

    public async Task<ConsoleServiceImportRun> StartLayerImportAsync(
        ConsoleServiceImportRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await _client.StartGeoservicesImportAsync(
                new HonuaAdminGeoservicesImportRequest
                {
                    ServiceUrl = request.ServiceUrl,
                    LayerId = request.LayerId,
                    TableName = request.TableName,
                    TargetSchema = request.TargetSchema,
                    OverwriteExisting = request.OverwriteExisting,
                    AutoPublish = request.AutoPublish,
                    ServiceName = request.ServiceName,
                    Credentials = MapImportCredentials(request.Auth),
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } job && !string.IsNullOrWhiteSpace(job.JobId))
        {
            return new ConsoleServiceImportRun
            {
                Succeeded = true,
                JobId = job.JobId,
                State = "Queued",
                Detail = job.Message,
            };
        }

        var issue = result.Issue;
        return new ConsoleServiceImportRun
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server could not queue the import.",
            Unconfirmed = issue is null or { StatusCode: null or >= 200 and < 300 or 408 or 500 or 502 or 504 },
        };
    }

    public async Task<ConsoleServiceImportJob> GetImportJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        var result = await _client.GetGeoservicesImportJobAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } progress)
        {
            return MapJob(jobId, progress);
        }

        var issue = result.Issue;
        // A failed reading is not the same as a failed import. A transport blip or a transient 5xx must not
        // be mapped to a TERMINAL failure that stops polling while the server import is still running; only a
        // definitive client-side outcome (auth/permission, or an unsupported/missing contract) ends polling.
        var transient = IsTransientIssue(issue);
        return new ConsoleServiceImportJob
        {
            JobId = jobId,
            Status = issue?.State ?? "Unavailable",
            Terminal = !transient,
            Succeeded = false,
            TransientFailure = transient,
            Detail = issue?.Detail ?? "The Honua server could not report the import job.",
        };
    }

    // Distinguishes a transport/transient failure (worth retrying — the import may still be running) from a
    // definitive issue that will not change by polling again. Transport failures carry no status code; 5xx and
    // the standard transient 408/429 statuses may recover; everything else (401/403/404/405/501, other 4xx)
    // is definitive.
    private static bool IsTransientIssue(HonuaAdminEndpointIssue? issue)
    {
        if (issue is null)
        {
            // No data and no issue is anomalous; retry rather than declaring the in-flight import dead.
            return true;
        }

        return issue.StatusCode switch
        {
            null => true,
            408 or 429 => true,
            >= 500 => true,
            _ => false,
        };
    }

    private static ConsoleServiceImportJob MapJob(string jobId, HonuaAdminGeoservicesImportProgress progress)
    {
        var (label, terminal, succeeded) = MapStatus(progress.Status);
        var differences = ImportDifferences(progress);
        var unverified = progress.Status == GeoservicesImportStatus.Completed && differences.Count > 0;
        return new ConsoleServiceImportJob
        {
            JobId = jobId,
            Status = unverified ? "Completed, unverified" : label,
            Terminal = terminal,
            Succeeded = succeeded && !unverified,
            Unverified = unverified,
            Differences = differences,
            FeaturesProcessed = progress.FeaturesProcessed,
            EstimatedTotalFeatures = progress.EstimatedTotalFeatures,
            PercentComplete = progress.PercentComplete,
            TableName = progress.TableName,
            PublishedLayerId = progress.PublishedLayerId,
            Detail = progress.ErrorMessage ?? progress.CurrentPhase,
        };
    }

    private static IReadOnlyList<string> ImportDifferences(HonuaAdminGeoservicesImportProgress progress)
    {
        var differences = new List<string>();
        if (progress.FidelityVerdict is { Length: > 0 } verdict && verdict != FullFidelityVerdict)
        {
            differences.Add($"Fidelity: {verdict}.");
        }

        if (progress.FailedFeatures > 0)
        {
            differences.Add($"{progress.FailedFeatures:N0} feature(s) failed to copy.");
        }

        if (progress.FailedAttachments > 0)
        {
            differences.Add($"{progress.FailedAttachments:N0} of {progress.AttachmentsProcessed + progress.FailedAttachments:N0} attachment(s) were not copied.");
        }

        differences.AddRange(progress.FidelityDifferences
            .Select(difference => difference.Summary)
            .Where(summary => !string.IsNullOrWhiteSpace(summary)));
        differences.AddRange(progress.Warnings.Where(warning => !string.IsNullOrWhiteSpace(warning)));
        return differences.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static (string Label, bool Terminal, bool Succeeded) MapStatus(GeoservicesImportStatus? status) => status switch
    {
        GeoservicesImportStatus.Queued => ("Queued", false, false),
        GeoservicesImportStatus.Discovering => ("Discovering", false, false),
        GeoservicesImportStatus.RetrievingFeatures => ("Retrieving features", false, false),
        GeoservicesImportStatus.CreatingTable => ("Creating table", false, false),
        GeoservicesImportStatus.InsertingFeatures => ("Inserting features", false, false),
        GeoservicesImportStatus.Publishing => ("Publishing", false, false),
        GeoservicesImportStatus.CopyingAttachments => ("Copying attachments", false, false),
        GeoservicesImportStatus.Validating => ("Validating", false, false),
        GeoservicesImportStatus.Completed => ("Completed", true, true),
        GeoservicesImportStatus.NeedsReview => ("Needs review", true, false),
        GeoservicesImportStatus.Failed => ("Failed", true, false),
        GeoservicesImportStatus.Cancelled => ("Cancelled", true, false),
        _ => ("Working", false, false),
    };

    private static HonuaAdminGeoservicesImportCredentials? MapImportCredentials(ConsoleServiceImportAuth? auth)
    {
        if (auth is null || !auth.RequiresCredentials)
        {
            return null;
        }

        // Forward discovery credentials onto the import credential descriptor. The server encrypts inline
        // tokens and passwords in its operation secret store for the job's lifetime and strips them before
        // enqueueing (or rejects them if the secret store is unavailable).
        return auth.Mode switch
        {
            "token" => new HonuaAdminGeoservicesImportCredentials { Mode = "token", AccessToken = auth.Token },
            "oauth" => new HonuaAdminGeoservicesImportCredentials { Mode = "oauth", AccessToken = auth.Token },
            "basic" => new HonuaAdminGeoservicesImportCredentials
            {
                Mode = "basic",
                Username = auth.Username,
                Password = auth.Password,
            },
            "arcgis-token" => new HonuaAdminGeoservicesImportCredentials
            {
                Mode = "arcgis-token",
                Username = auth.Username,
                Password = auth.Password,
                TokenUrl = auth.TokenUrl,
                Referer = auth.Referer,
            },
            _ => new HonuaAdminGeoservicesImportCredentials { Mode = auth.Mode },
        };
    }

    private static HonuaAdminExternalServiceCredentials? MapCredentials(ConsoleServiceImportAuth? auth)
    {
        if (auth is null || !auth.RequiresCredentials)
        {
            return null;
        }

        return new HonuaAdminExternalServiceCredentials
        {
            Mode = auth.Mode,
            Username = auth.Username,
            Password = auth.Password,
            Token = auth.Token,
            TokenUrl = auth.TokenUrl,
            ClientId = auth.ClientId,
            ClientSecret = auth.ClientSecret,
            Referer = auth.Referer,
        };
    }

    private static IReadOnlyList<ConsoleServiceImportService> MapServices(HonuaAdminExternalServiceDiscovery discovery)
    {
        // Prefer the per-service hierarchy; fall back to a single synthetic service from the flat candidate list
        // for older servers that don't return the Services array.
        var discoveredServices = discovery.Services ?? [];
        if (discoveredServices.Count > 0)
        {
            return discoveredServices
                .Select(service => new ConsoleServiceImportService
                {
                    ServiceName = string.IsNullOrWhiteSpace(service.ServiceName)
                        ? (service.ServiceUrl ?? "service")
                        : service.ServiceName!,
                    ServiceType = service.ServiceType,
                    FolderPath = service.FolderPath,
                    ServiceUrl = service.ServiceUrl,
                    Srid = service.Srid,
                    Layers = MapLayers(service.Candidates ?? []),
                })
                .ToArray();
        }

        return
        [
            new ConsoleServiceImportService
            {
                ServiceName = discovery.ServiceName ?? "service",
                ServiceType = discovery.ServiceType,
                ServiceUrl = discovery.NormalizedUrl,
                Srid = discovery.Srid,
                Layers = MapLayers(discovery.Candidates ?? []),
            }
        ];
    }

    private static IReadOnlyList<ConsoleServiceImportLayer> MapLayers(
        IReadOnlyList<HonuaAdminExternalLayerCandidate> candidates) =>
        candidates
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Name))
            .Select(candidate => new ConsoleServiceImportLayer
            {
                LayerId = candidate.LayerId,
                Name = candidate.Name!,
                GeometryType = candidate.GeometryType,
                FeatureCount = candidate.FeatureCount,
                ServiceUrl = candidate.ServiceUrl,
            })
            .ToArray();
}
