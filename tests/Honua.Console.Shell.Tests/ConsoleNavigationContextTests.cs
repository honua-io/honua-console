using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleNavigationContextTests
{
    [Theory]
    [InlineData("environments", "Environments")]
    [InlineData("support", "Support")]
    [InlineData("release-notes", "Release notes")]
    [InlineData("operate/health", "Health")]
    [InlineData("operate/jobs/job-abc", "job-abc")]
    [InlineData("studio/styles", "Styles")]
    [InlineData("operate/connections/new/object-storage", "Object storage")]
    [InlineData("operate/resources/77460000-0000-0000-0000-000000000001-layer-1", "Dataset")]
    public void PageContextLabelNamesTopLevelAreasAndKeepsIdentifiers(string relativePath, string expected) =>
        Assert.Equal(expected, ConsoleNavigation.ContextForPath(relativePath, ConsoleNavigation.Groups).Label);
}
