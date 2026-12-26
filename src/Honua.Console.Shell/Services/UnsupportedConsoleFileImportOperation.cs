using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleFileImportOperation : IConsoleFileImportOperation
{
    public Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<HonuaAdminImportFormats> GetImportFormatsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new HonuaAdminImportFormats());

    public Task<ConsoleFileImportPreview> PreviewAsync(byte[] bytes, string fileName, CancellationToken cancellationToken = default, string? sourceLayer = null) =>
        Task.FromResult(ConsoleFileImportPreview.MissingBinding("Connect to a server before checking the file."));

    public Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(
        string query, string authorityBinding, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(
            OperateSectionStatus.Unavailable, "Connect to a server before searching coordinate systems."));

    public Task<ConsoleFileImportResult> ImportAsync(
        ConsoleFileImportCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleFileImportResult.MissingBinding(
            "Configure Honua:Server:BaseUrl or HONUA_SERVER_BASE_URL so the console can import files to honua-server."));

    public Task<ConsoleFileImportResult> ReadImportJobAsync(ConsoleFileImportResult pending, CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleFileImportResult.MissingBinding("Connect to a server before following an import."));
}
