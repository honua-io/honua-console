namespace Honua.Console.Web.Runtime;

// Requests that store nothing the operator typed, so a form that is still unsaved keeps its draft when one
// succeeds. Every other accepted write drops the draft: a missing entry costs a draft, never stale text.
internal static class DraftKeepingRequests
{
    private const string AnyValue = "*";

    private static readonly string[][] Routes =
    [
        .. new[]
        {
            "api/v1/admin/alerts/rules/test",
            "api/v1/admin/connections/test",
            "api/v1/admin/connections/*/test",
            "api/v1/admin/external-services/discover",
            "api/v1/admin/forms/*/versions/*/validate",
            "api/v1/admin/import/preview",
            "api/v1/admin/oidc/providers/*/test",
            "api/v1/console/actions/check",
            "api/v1/console/workflow-packages/*/versions/*/dry-run",
            "api/v1/console/workflow-packages/*/versions/*/validate",
            "api/v1/temporal/services/*/layers/*/rollback/plan",
        }.Select(route => route.Split('/'))
    ];

    public static bool Contains(HttpRequestMessage request) =>
        request.Method == HttpMethod.Post
        && request.RequestUri is { } target
        && Routes.Any(route => EndsWith(target.AbsolutePath.Split('/'), route));

    private static bool EndsWith(string[] path, string[] route) =>
        path.Length >= route.Length
        && path[^route.Length..].Zip(route).All(pair => pair.Second == AnyValue || pair.First == pair.Second);
}
