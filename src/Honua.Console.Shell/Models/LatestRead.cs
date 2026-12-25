using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// Reads the same thing more than once. An answer that arrives after a later read was started is dropped.
public sealed class LatestRead<T>
{
    private int _started;

    public LastRead<T>? Shown { get; private set; }

    public async Task ReadAsync(Func<Task<OperateSectionResult<T>>> read)
    {
        var number = ++_started;
        var result = await read();
        if (number == _started)
        {
            Shown = LastRead<T>.Next(Shown, result);
        }
    }
}
