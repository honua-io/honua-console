using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleTimeInfoOperation
{
    Task<ConsoleServiceTimeInfo> GetTimeInfoAsync(string serviceName, CancellationToken cancellationToken = default);
}
