using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ReadPolicyRulesTests
{
    [Theory]
    [InlineData("lots", "LOTS", "viewer on roads/LOTS (owner)")]
    [InlineData("lots", "*", "viewer on roads/* (owner)")]
    [InlineData("*", "trees", "viewer on roads/trees (owner)")]
    [InlineData("lots", "trees", "Other row policies that can apply to the same layers: none.")]
    public void PoliciesOfOtherServicesAreListedWhenTheLayerNamesCanMeet(string changed, string other, string expected)
    {
        var text = ReadPolicyRules.ChangingRows(changed, [new(other, $"viewer on roads/{other} (owner)")]);

        Assert.Contains(expected, text, StringComparison.Ordinal);
    }
}
