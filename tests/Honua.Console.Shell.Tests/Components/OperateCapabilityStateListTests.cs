using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests.Components;

public sealed class OperateCapabilityStateListTests
{
    [Fact]
    public void AMissingServerFeatureReadsInPlainLanguageWithoutTheApiPath()
    {
        using var context = new BunitContext();
        var issue = AdminEndpointIssueFactory.CreateIssue("/api/v1/admin/geoprocessing/jobs", HttpStatusCode.NotFound);
        var state = OperateCapabilityState.FromIssue("geoprocessing", issue);

        var list = context.Render<OperateCapabilityStateList>(parameters => parameters.Add(p => p.States, [state]));

        Assert.Contains("This server version does not offer this feature.", list.Markup, StringComparison.Ordinal);
        Assert.Contains("Not available", list.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/", list.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTP 404", list.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Unsupported", list.Markup, StringComparison.Ordinal);
    }
}
