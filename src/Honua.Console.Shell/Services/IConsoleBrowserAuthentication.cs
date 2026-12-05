namespace Honua.Console.Shell.Services;

public interface IConsoleBrowserAuthentication
{
    bool SupportsPasswordSignIn { get; }

    // When the current sign-in ends; the server offers no way to extend it.
    DateTimeOffset? SessionExpiresAt => null;
    Task<Uri?> SignOutAsync(CancellationToken cancellationToken = default);
    Task SignInAsync(string password, CancellationToken cancellationToken = default);
    Task SignInAsync(string username, string password, CancellationToken cancellationToken = default) =>
        SignInAsync(password, cancellationToken);
}
