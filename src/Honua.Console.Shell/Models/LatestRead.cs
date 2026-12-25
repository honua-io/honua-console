using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// Reads the same thing more than once. Of the answers that arrive, the one to the latest read counts,
// but a failed answer does not replace a good one to an earlier read, also when that one arrives later.
public sealed class LatestRead<T>
{
    private int _started;
    private int _shown;
    private int _failed;

    public LastRead<T>? Shown { get; private set; }

    public async Task ReadAsync(Func<Task<OperateSectionResult<T>>> read)
    {
        var number = ++_started;
        var result = await read();
        if (result.IsAllowed && number > _shown)
        {
            _shown = number;
            Shown = new(result) { IsStale = number < _failed };
        }
        else if (!result.IsAllowed && number > Math.Max(_shown, _failed))
        {
            _failed = number;
            Shown = LastRead<T>.Next(Shown, result);
        }
    }
}
