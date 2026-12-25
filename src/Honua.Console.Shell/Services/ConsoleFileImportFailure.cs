using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// A failure code of the import service that does not mean "nothing was imported, try again".
internal sealed record ConsoleFileImportFailure(string? Code, string? Reason)
{
    public ConsoleFileImportResult? DescribeFor(string tableName, HonuaAdminImportLoadMode loadMode) => Code switch
    {
        HonuaAdminImportProblemCodes.TargetExists => ConsoleFileImportResult.TargetExists(tableName),
        HonuaAdminImportProblemCodes.PublishedLayerNotRefreshed => ConsoleFileImportResult.LayerNotRefreshed(tableName, Reason),
        HonuaAdminImportProblemCodes.ServerFault => WithReason(ConsoleFileImportResult.Unverified(tableName, loadMode)),
        _ => null
    };

    private ConsoleFileImportResult WithReason(ConsoleFileImportResult result) =>
        string.IsNullOrWhiteSpace(Reason) ? result : result with { Detail = $"{result.Detail} The server's message: {Reason}" };
}
