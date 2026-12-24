namespace Honua.Console.Shell.Models;

public sealed record ConnectionEditDraft
{
    private const int HighestPort = 65535;

    public string Host { get; set; } = string.Empty;

    // Null when the connection declares no port, as with a secret that holds the whole address.
    public int? Port { get; set; }

    public string DatabaseName { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string SslMode { get; set; } = "Prefer";

    public string Description { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public static ConnectionEditDraft From(ConsoleConnectionDetail detail) => new()
    {
        Host = detail.Host ?? string.Empty,
        Port = detail.Port,
        DatabaseName = detail.DatabaseName ?? string.Empty,
        Username = detail.Username ?? string.Empty,
        SslMode = string.IsNullOrWhiteSpace(detail.SslMode) ? "Prefer" : detail.SslMode,
        Description = detail.Description ?? string.Empty,
        IsActive = detail.IsActive
    };

    // An update cannot remove a stored value: the server refuses an empty one and keeps one that is left out.
    public string? ProblemAgainst(ConnectionEditDraft stored) =>
        IsCleared(Host, stored.Host) || IsCleared(DatabaseName, stored.DatabaseName) || IsCleared(Username, stored.Username)
            ? "Host, database and username can be changed but not removed. Enter a value. Nothing was changed."
        : Password.Length > 0 && string.IsNullOrWhiteSpace(Password) ? "A password cannot be only spaces. Nothing was changed."
        : Port == stored.Port ? null
        : Port is null ? "A stored port can be changed but not removed. Enter a port between 1 and 65535. Nothing was changed."
        : Port is < 1 or > HighestPort ? "Enter a port between 1 and 65535. Nothing was changed."
        : null;

    // The server keeps the stored value of every field the update leaves out.
    public ConsoleConnectionUpdateCommand ChangesFrom(ConnectionEditDraft stored)
    {
        var sslMode = SslMode == stored.SslMode ? null : SslMode;
        return new ConsoleConnectionUpdateCommand
        {
            Host = ChangedValue(Host, stored.Host),
            Port = Port == stored.Port ? null : Port,
            DatabaseName = ChangedValue(DatabaseName, stored.DatabaseName),
            Username = ChangedValue(Username, stored.Username),
            Password = Password.Length == 0 ? null : Password,
            SslRequired = sslMode is null ? null : ConsoleSslModes.Encrypts(sslMode),
            SslMode = sslMode,
            Description = Description == stored.Description ? null : Description.Trim(),
            IsActive = IsActive == stored.IsActive ? null : IsActive
        };
    }

    private static bool IsCleared(string value, string stored) =>
        string.IsNullOrWhiteSpace(value) && !string.IsNullOrWhiteSpace(stored);

    private static string? ChangedValue(string value, string stored) =>
        value == stored ? null : value.Trim();
}
