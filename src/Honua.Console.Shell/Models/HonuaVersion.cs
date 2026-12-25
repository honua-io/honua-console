using System.Globalization;

namespace Honua.Console.Shell.Models;

public enum VersionOrder
{
    NotComparable,
    Older,
    Same,
    Newer,
}

public static class HonuaVersion
{
    private const int CoreLength = 3;

    // The release tooling of honua-server gives an order only to releases and to "-rc.<number>" (container-version.py,
    // rc-channel-tag.yml). Nightly, dev and trunk builds carry a commit id, and "-aot" names an image variant.
    public static VersionOrder Compare(string? version, string? other)
    {
        var left = Parse(version);
        var right = Parse(other);
        if (left is null || right is null)
        {
            return VersionOrder.NotComparable;
        }

        if (left.HasSameTextAs(right))
        {
            return VersionOrder.Same;
        }

        if (!left.HasKnownOrder || !right.HasKnownOrder)
        {
            return VersionOrder.NotComparable;
        }

        var core = CompareNumbers(left.Core, right.Core);
        var order = ToOrder(core != 0 ? core : Nullable.Compare(left.CandidateRank, right.CandidateRank));
        return order == VersionOrder.Same && left.Build != right.Build ? VersionOrder.NotComparable : order;
    }

    private static ParsedVersion? Parse(string? value)
    {
        var textAndBuild = (value ?? string.Empty).Trim().Split('+', 2);
        var text = textAndBuild[0];
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        var parts = text.Split('-', 2);
        var core = ParseNumbers(parts[0].Split('.'));
        if (core is null || core.Length > CoreLength || parts is [_, ""])
        {
            return null;
        }

        Array.Resize(ref core, CoreLength);
        return new ParsedVersion(core, parts.ElementAtOrDefault(1), textAndBuild.ElementAtOrDefault(1));
    }

    private static int[]? ParseNumbers(string[] parts)
    {
        var numbers = new int[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[index]))
            {
                return null;
            }
        }

        return numbers;
    }

    private static int CompareNumbers(int[] left, int[] right) => left.AsSpan().SequenceCompareTo(right);

    private static VersionOrder ToOrder(int comparison) => comparison switch
    {
        < 0 => VersionOrder.Older,
        0 => VersionOrder.Same,
        _ => VersionOrder.Newer,
    };

    private sealed record ParsedVersion(int[] Core, string? Suffix, string? Build)
    {
        private const string CandidatePrefix = "rc.";

        public bool HasKnownOrder => Core.Any(number => number != 0) && CandidateRank is not null;

        // A release comes after all of its candidates. Null for a suffix without a known order.
        public int? CandidateRank => Suffix is null ? int.MaxValue
            : Suffix.StartsWith(CandidatePrefix, StringComparison.OrdinalIgnoreCase)
                && ParseNumbers([Suffix[CandidatePrefix.Length..]]) is [var number] ? number : null;

        public bool HasSameTextAs(ParsedVersion other) =>
            Core.SequenceEqual(other.Core)
            && string.Equals(Suffix, other.Suffix, StringComparison.OrdinalIgnoreCase)
            && Build == other.Build;
    }
}

public static class HonuaVersionPresentation
{
    public static string Describe(VersionOrder order) => order switch
    {
        VersionOrder.Newer => "is newer than the running version",
        VersionOrder.Same => "is the same as the running version",
        VersionOrder.Older => "is older than the running version",
        _ => "cannot be compared with the running version",
    };
}
