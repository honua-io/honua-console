using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LatestReadTests
{
    private static readonly OperateSectionResult<string> Failed = OperateSectionResult<string>.Denied(OperateSectionStatus.Unavailable, "not reachable");

    private readonly LatestRead<string> _reads = new();
    private readonly TaskCompletionSource<OperateSectionResult<string>> _older = new();
    private readonly TaskCompletionSource<OperateSectionResult<string>> _newer = new();

    [Fact]
    public async Task GoodAnswer_IsShownAsOldWhenTheLaterReadHadAlreadyFailed()
    {
        await FinishNewerFirstAsync(Failed, Good("older"));

        Assert.Equal(("older", true), (_reads.Shown!.Result.Value, _reads.Shown.IsStale));
    }

    [Fact]
    public async Task OlderAnswers_DoNotReplaceTheAnswerToALaterRead()
    {
        await FinishNewerFirstAsync(Good("newer"), Good("older"));
        Assert.Equal(("newer", false), (_reads.Shown!.Result.Value, _reads.Shown.IsStale));

        var latest = new LatestReadTests();
        await latest.FinishNewerFirstAsync(Good("newer"), Failed);
        Assert.Equal(("newer", false), (latest._reads.Shown!.Result.Value, latest._reads.Shown.IsStale));
    }

    private async Task FinishNewerFirstAsync(OperateSectionResult<string> newer, OperateSectionResult<string> older)
    {
        var first = _reads.ReadAsync(() => _older.Task);
        var second = _reads.ReadAsync(() => _newer.Task);
        _newer.SetResult(newer);
        await second;
        _older.SetResult(older);
        await first;
    }

    private static OperateSectionResult<string> Good(string value) => OperateSectionResult<string>.Allowed(value);
}
