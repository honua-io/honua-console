using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

internal static class CatalogOrdering
{
    public static IEnumerable<ConsoleContentSummary> WithTag(this IEnumerable<ConsoleContentSummary> items, string tag) =>
        string.IsNullOrWhiteSpace(tag)
            ? items
            : items.Where(item => item.Tags.Contains(tag.Trim(), StringComparer.OrdinalIgnoreCase));

    public static IEnumerable<ConsoleContentSummary> SortedFor(this IEnumerable<ConsoleContentSummary> items, CatalogListRequest request) =>
        request.Sort switch
        {
            CatalogSortOptions.ModifiedDesc => items.OrderByDescending(static item => item.Modified),
            CatalogSortOptions.ModifiedAsc => items.OrderBy(static item => item.Modified),
            CatalogSortOptions.TitleAsc => items.OrderBy(static item => item.Title, StringComparer.OrdinalIgnoreCase),
            CatalogSortOptions.TitleDesc => items.OrderByDescending(static item => item.Title, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderByDescending(item => MatchesTitle(item, request.Query)).ThenByDescending(static item => item.Modified)
        };

    public static IReadOnlyDictionary<string, int> CountByType(this IEnumerable<ConsoleContentSummary> items) =>
        items.GroupBy(static item => item.Type, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.Ordinal);

    private static bool MatchesTitle(ConsoleContentSummary item, string query) =>
        !string.IsNullOrWhiteSpace(query) && item.Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
}
