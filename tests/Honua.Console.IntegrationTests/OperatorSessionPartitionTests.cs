using System.Security.Claims;
using Honua.Console.Web.Auth;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Honua.Console.Web;

namespace Honua.Console.IntegrationTests;

public sealed class OperatorSessionPartitionTests
{
    [Fact]
    public void ProfileAuthorityAndPathAreOpaquePartitionBoundaries()
    {
        var first = new Uri("https://server.test/honua/");
        var partition = OperatorSessionPartition.For("operator", "profile", first);
        Assert.True(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("operator", "profile", first)));
        Assert.False(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("operator", "profile", new Uri("https://server.test/other/"))));
        Assert.False(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("operator", "profile", new Uri("https://different.test/honua/"))));
        Assert.DoesNotContain("server.test", partition, StringComparison.Ordinal);
        Assert.Equal(partition, OperatorSessionPartition.For("operator", "profile", new Uri("https://server.test/honua")));
    }

    [Fact]
    public void HostOperatorPartitionCannotCollideThroughDelimiterValues()
    {
        Assert.NotEqual(OperatorSessionPartition.For("a\nb", "c"), OperatorSessionPartition.For("a", "b\nc"));
        Assert.Equal(64, OperatorSessionPartition.For("operator", "profile").Length);
    }

    [Fact]
    public void SessionPartitionCannotBorrowAnotherOperatorOrProfile()
    {
        var partition = OperatorSessionPartition.For("original", "profile");
        Assert.True(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("original", "profile")));
        Assert.False(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("other", "profile")));
        Assert.False(OperatorSessionPartition.Matches(partition, OperatorSessionPartition.For("original", "other-profile")));
        Assert.False(OperatorSessionPartition.Matches(default, OperatorSessionPartition.For("original", "profile")));
        Assert.False(OperatorSessionPartition.Matches(new Microsoft.Extensions.Primitives.StringValues([partition, partition]), OperatorSessionPartition.For("original", "profile")));
    }

    [Fact]
    public void HumanCookieTransportAcceptsTheExactCapturedAuthority() =>
        Assert.True(MatchesAfterChange("same"));

    [Theory]
    [InlineData("uri")]
    [InlineData("path")]
    [InlineData("profile")]
    [InlineData("principal")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("anonymous")]
    public void HumanCookieTransportRefusesAChangedCapturedAuthority(string changed) =>
        Assert.False(MatchesAfterChange(changed));

    private static bool MatchesAfterChange(string changed)
    {
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "human")], "cookie"));
        var operators = new ConsoleOperatorContext(new HttpContextAccessor { HttpContext = context });
        using var services = new ServiceCollection().AddSingleton<IConsoleOperatorContext>(operators).BuildServiceProvider();
        context.RequestServices = services;
        var profile = new ConsoleEnvironmentProfile { Id = "profile", ServerBaseUri = new Uri("https://honua.test/base/") };
        var partition = OperatorSessionPartition.For(operators.RequireOperatorKey(), profile.Id, profile.ServerBaseUri);
        context.Request.Headers["X-Honua-Session-Partition"] = partition;
        if (changed == "uri") profile = new() { Id = "profile", ServerBaseUri = new Uri("https://other.test/base/") };
        if (changed == "path") profile = new() { Id = "profile", ServerBaseUri = new Uri("https://honua.test/other/") };
        if (changed == "profile") profile = new() { Id = "other", ServerBaseUri = profile.ServerBaseUri };
        if (changed == "principal") context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "other")], "cookie"));
        if (changed == "anonymous") context.User = new ClaimsPrincipal(new ClaimsIdentity());
        if (changed == "missing") context.Request.Headers.Remove("X-Honua-Session-Partition");
        if (changed == "duplicate") context.Request.Headers["X-Honua-Session-Partition"] = new Microsoft.Extensions.Primitives.StringValues([partition, partition]);
        return OperatorSessionPartition.MatchesBrowserPartition(context, profile);
    }
}
