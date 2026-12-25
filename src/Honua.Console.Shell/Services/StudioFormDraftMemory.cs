using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Versions that were a form's current draft before a command that can make another one current. They are only hints:
// such a command may not have happened, and somebody else may have published a version, so each check reads the stored versions.
public sealed class StudioFormDraftMemory
{
    private readonly Dictionary<string, SortedSet<int>> _versions = new(StringComparer.Ordinal);

    public void Remember(string formId, int? version)
    {
        if (version is not { } draft)
        {
            return;
        }

        if (!_versions.TryGetValue(formId, out var remembered))
        {
            _versions[formId] = remembered = [];
        }

        remembered.Add(draft);
    }

    public void Forget(string formId, int version)
    {
        if (_versions.TryGetValue(formId, out var remembered))
        {
            remembered.Remove(version);
        }
    }

    // Forgets every version that is the current draft or is not stored as a draft, and names the others.
    public async Task<StudioFormEarlierDrafts> CheckAsync(
        IStudioFormPackageDataSource source, string formId, int? justReplaced = null)
    {
        Remember(formId, justReplaced);
        if (!_versions.TryGetValue(formId, out var remembered) || remembered.Count == 0)
        {
            return StudioFormEarlierDrafts.None;
        }

        var stored = await source.ReadDraftsAsync(formId);
        if (stored.Issue is { } issue)
        {
            return NotChecked(formId, issue);
        }

        remembered.RemoveWhere(version => version == stored.Current || !stored.Versions.Contains(version));
        return new StudioFormEarlierDrafts([.. remembered]);
    }

    public static StudioFormEarlierDrafts NotChecked(string formId, StudioFormCapabilityState issue) =>
        new([], $"The Console could not check which earlier drafts of {formId} are still stored. {issue.Detail}");
}
