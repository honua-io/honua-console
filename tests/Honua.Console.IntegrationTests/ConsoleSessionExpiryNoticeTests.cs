using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class ConsoleSessionExpiryNoticeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WarnsBeforeTheSignInEnds()
    {
        using var ctx = Context(Now.AddMinutes(4).AddSeconds(10));

        var notice = ctx.Render<ConsoleSessionExpiryNotice>();

        var warning = notice.Find("[data-session-expiry-warning]");
        Assert.Contains("in 5 minutes", warning.TextContent, StringComparison.Ordinal);
        Assert.Contains("cannot be extended", warning.TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(-1)]
    public void StaysQuietOutsideTheWarningWindow(int minutesLeft)
    {
        using var ctx = Context(Now.AddMinutes(minutesLeft));

        var notice = ctx.Render<ConsoleSessionExpiryNotice>();

        Assert.Empty(notice.FindAll("[data-session-expiry-warning]"));
    }

    private static BunitContext Context(DateTimeOffset expiresAt)
    {
        var ctx = new BunitContext();
        ctx.Services.AddSingleton<TimeProvider>(new FixedClock(Now));
        ctx.Services.AddSingleton<IConsoleBrowserAuthentication>(new ExpiringSession(expiresAt));
        return ctx;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ExpiringSession(DateTimeOffset expiresAt) : IConsoleBrowserAuthentication
    {
        public bool SupportsPasswordSignIn => false;

        public DateTimeOffset? SessionExpiresAt => expiresAt;

        public Task<Uri?> SignOutAsync(CancellationToken cancellationToken = default) => Task.FromResult<Uri?>(null);

        public Task SignInAsync(string password, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
