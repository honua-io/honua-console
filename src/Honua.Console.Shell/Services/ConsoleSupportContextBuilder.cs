using System.Reflection;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed record ConsoleSupportContext
{
    public string? UserId { get; init; }

    public string? UserDisplayName { get; init; }

    public string? TenantId { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];

    public string EnvironmentKind { get; init; } = string.Empty;

    public string? EnvironmentName { get; init; }

    public string? ServerUri { get; init; }

    public string AppVersion { get; init; } = string.Empty;

    public string Commit { get; init; } = string.Empty;

    public string CurrentRoute { get; init; } = string.Empty;

    public IReadOnlyList<OperateRecentError> RecentErrors { get; init; } = [];

    public string? RecentErrorsNote { get; init; }

    public string ToSymptomContext()
    {
        var builder = new StringBuilder();
        builder.AppendLine("--- Console-captured context ---");
        AppendIfPresent(builder, "User", string.IsNullOrWhiteSpace(UserDisplayName) ? UserId : $"{UserDisplayName} ({UserId})");
        AppendIfPresent(builder, "Tenant", TenantId);
        if (Roles.Count > 0)
        {
            builder.AppendLine($"Roles: {string.Join(", ", Roles)}");
        }

        AppendIfPresent(builder, "Environment", string.IsNullOrWhiteSpace(EnvironmentName)
            ? EnvironmentKind
            : $"{EnvironmentName} ({EnvironmentKind})");
        AppendIfPresent(builder, "Server", ServerUri);
        AppendIfPresent(builder, "Console version", AppVersion);
        AppendIfPresent(builder, "Console commit", Commit);
        AppendIfPresent(builder, "Route", CurrentRoute);

        if (RecentErrors.Count > 0)
        {
            builder.AppendLine($"Recent server errors ({RecentErrors.Count}):");
            foreach (var error in RecentErrors)
            {
                builder.AppendLine(
                    $"  - {error.Timestamp:u} HTTP {error.StatusCode} {error.Path} [{error.CorrelationId}] {error.Message}");
            }
        }
        else if (!string.IsNullOrWhiteSpace(RecentErrorsNote))
        {
            builder.AppendLine($"Recent server errors: {RecentErrorsNote}");
        }

        return builder.ToString().TrimEnd();
    }

    // The scoped telemetry key is a secret sent only on the request and never rendered back, and blank inputs are omitted from the wire.
    public SupportContextRequest ToContextRequest(string? scopedKey = null)
    {
        SupportContextUser? user = null;
        if (!string.IsNullOrWhiteSpace(UserId) || !string.IsNullOrWhiteSpace(UserDisplayName))
        {
            user = new SupportContextUser
            {
                Id = Trimmed(UserId),
                DisplayName = Trimmed(UserDisplayName)
            };
        }

        SupportContextTenant? tenant = null;
        if (!string.IsNullOrWhiteSpace(TenantId))
        {
            tenant = new SupportContextTenant { Id = Trimmed(TenantId) };
        }

        IReadOnlyList<SupportContextError>? recentErrors = null;
        if (RecentErrors.Count > 0)
        {
            recentErrors = RecentErrors
                .Select(error => new SupportContextError
                {
                    Timestamp = error.Timestamp,
                    Message = Trimmed(error.Message),
                    CorrelationId = Trimmed(error.CorrelationId),
                    Path = Trimmed(error.Path),
                    StatusCode = error.StatusCode
                })
                .ToList();
        }

        return new SupportContextRequest
        {
            SchemaVersion = "1.0",
            User = user,
            Tenant = tenant,
            EnvKind = Trimmed(EnvironmentKind),
            AppVersion = Trimmed(AppVersion),
            Commit = Trimmed(Commit),
            Route = Trimmed(CurrentRoute),
            RecentErrors = recentErrors,
            InstanceUrl = Trimmed(ServerUri),
            ScopedKey = Trimmed(scopedKey)
        };
    }

    private static void AppendIfPresent(StringBuilder builder, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            builder.AppendLine($"{label}: {value.Trim()}");
        }
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class ConsoleSupportContextBuilder
{
    private readonly IConsoleEnvironmentProfileStore _profileStore;
    private readonly IConsoleAccountSessionStore _sessionStore;
    private readonly IConsoleOperateObservabilityClient _observabilityClient;

    public ConsoleSupportContextBuilder(
        IConsoleEnvironmentProfileStore profileStore,
        IConsoleAccountSessionStore sessionStore,
        IConsoleOperateObservabilityClient observabilityClient)
    {
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _observabilityClient = observabilityClient ?? throw new ArgumentNullException(nameof(observabilityClient));
    }

    public async Task<ConsoleSupportContext> CaptureAsync(
        string currentRoute,
        CancellationToken cancellationToken = default)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        ConsoleAccountSession? session = null;
        if (profile is not null && profile.Account.AuthMode != ConsoleAccountAuthMode.Anonymous)
        {
            session = await _sessionStore.GetSessionAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<OperateRecentError> recentErrors = [];
        string? recentErrorsNote = null;
        if (profile is not null)
        {
            var errors = await _observabilityClient.GetRecentErrorsAsync(10, cancellationToken).ConfigureAwait(false);
            if (errors.IsAllowed)
            {
                recentErrors = errors.Value!;
            }
            else
            {
                recentErrorsNote = string.IsNullOrWhiteSpace(errors.Message)
                    ? OperateSectionPresentation.FallbackMessage(errors.Status)
                    : errors.Message;
            }
        }

        return new ConsoleSupportContext
        {
            UserId = session?.AccountId ?? profile?.Account.AccountId,
            UserDisplayName = session?.DisplayName ?? profile?.Account.DisplayName,
            TenantId = session?.TenantId ?? profile?.TenantId,
            Roles = (session?.RoleIds ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            EnvironmentKind = profile?.EnvironmentKind ?? string.Empty,
            EnvironmentName = profile?.DisplayName,
            ServerUri = profile?.ServerBaseUri.AbsoluteUri,
            AppVersion = ResolveVersion(),
            Commit = ResolveCommit(),
            CurrentRoute = currentRoute,
            RecentErrors = recentErrors,
            RecentErrorsNote = recentErrorsNote
        };
    }

    // A static bundle has no process environment; the SDK stamps the source commit after the informational version's '+'.
    private static string? InformationalVersion =>
        (Assembly.GetEntryAssembly() ?? typeof(ConsoleSupportContextBuilder).Assembly)
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    private static string ResolveVersion() => FormatVersion(InformationalVersion);

    public static string FormatVersion(string? informationalVersion)
    {
        var version = informationalVersion?.Split('+', 2)[0].Trim();
        return string.IsNullOrWhiteSpace(version) ? "unknown" : version;
    }

    private static string ResolveCommit() =>
        FormatCommit(Environment.GetEnvironmentVariable("HONUA_CONSOLE_COMMIT_SHA"), InformationalVersion);

    public static string FormatCommit(string? environmentSha, string? informationalVersion)
    {
        var sha = string.IsNullOrWhiteSpace(environmentSha)
            ? informationalVersion?.Split('+', 2).ElementAtOrDefault(1)
            : environmentSha;
        if (string.IsNullOrWhiteSpace(sha)) return "unknown";
        return sha.Length > 12 ? sha[..12] : sha;
    }
}
