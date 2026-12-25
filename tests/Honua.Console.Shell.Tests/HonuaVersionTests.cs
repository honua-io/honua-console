using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class HonuaVersionTests
{
    [Theory]
    [InlineData("2026.1-rc.3", "2026.1-rc.2", VersionOrder.Newer)]
    [InlineData("2026.1-rc.10", "2026.1-rc.9", VersionOrder.Newer)]
    [InlineData("2026.1", "2026.1-rc.3", VersionOrder.Newer)]
    [InlineData("2026.1.0", "2026.1-rc.3", VersionOrder.Newer)]
    [InlineData("2026.1.1-rc.1", "2026.1", VersionOrder.Newer)]
    [InlineData("2026.2", "2026.1.1", VersionOrder.Newer)]
    [InlineData("2026.1", "2026.1.0", VersionOrder.Same)]
    [InlineData("v2026.1-RC.3", "2026.1.0-rc.3", VersionOrder.Same)]
    [InlineData("2026.1.0-rc.2+1a2b3c4", "2026.1.0-rc.2+1a2b3c4", VersionOrder.Same)]
    [InlineData("2026.1.0-rc.3+1a2b3c4", "2026.1.0-rc.2+9f8e7d6", VersionOrder.Newer)]
    [InlineData("2026.1.1-aot", "2026.1.1-aot", VersionOrder.Same)]
    [InlineData("0.0.0-trunk.842dd65d48b9", "0.0.0-trunk.842dd65d48b9", VersionOrder.Same)]
    public void OrdersReleasesAndTheirCandidates(string version, string other, VersionOrder expected)
    {
        Assert.Equal(expected, HonuaVersion.Compare(version, other));
        Assert.Equal(expected == VersionOrder.Newer ? VersionOrder.Older : expected, HonuaVersion.Compare(other, version));
    }

    [Theory]
    [InlineData("0.0.0-trunk.842dd65d48b9", "2026.1")]
    [InlineData("0.0.0-trunk.842dd65d48b9", "0.0.0-trunk.ed2109cfe623")]
    [InlineData("0.0.0", "2026.1")]
    [InlineData("2026.1.1-nightly.20261224", "2026.1.1-rc.1")]
    [InlineData("2026.1.1-aot", "2026.1.1")]
    [InlineData("2026.1.1-aot", "2026.1.0")]
    [InlineData("2026.1.0-rc.3-aot", "2026.1.0-rc.2")]
    [InlineData("2026.1.0-nightly.g1a2b3c4", "2026.1.0")]
    [InlineData("2026.1.0-dev.g1a2b3c4", "2026.1.0-dev.g9f8e7d6")]
    [InlineData("2026.1.0+1a2b3c4", "2026.1.0+9f8e7d6")]
    [InlineData("2026.1.0+1a2b3c4", "2026.1.0")]
    [InlineData("0.0.0-trunk.842dd65d48b9+1a2b3c4", "0.0.0-trunk.842dd65d48b9+9f8e7d6")]
    [InlineData("2026.1-", "2026.1")]
    [InlineData("2026.1-rc.", "2026.1-rc.3")]
    [InlineData("2026.1-rc", "2026.1-rc.3")]
    [InlineData("2026.1-rc.3.dirty", "2026.1-rc.3")]
    [InlineData("2026.1.1.1", "2026.1.1")]
    [InlineData("2026.99999999999", "2026.1")]
    [InlineData("not-a-version", "2026.1")]
    [InlineData("", "2026.1")]
    [InlineData(null, "2026.1")]
    public void VersionsWithoutAKnownOrderAreNotComparable(string? version, string other)
    {
        Assert.Equal(VersionOrder.NotComparable, HonuaVersion.Compare(version, other));
        Assert.Equal(VersionOrder.NotComparable, HonuaVersion.Compare(other, version));
    }
}
