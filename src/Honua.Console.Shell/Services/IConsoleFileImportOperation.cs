using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleFileImportOperation
{
    Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default);

    async Task<HonuaAdminImportFormats> GetImportFormatsAsync(CancellationToken cancellationToken = default) =>
        new() { SupportedExtensions = await GetSupportedExtensionsAsync(cancellationToken).ConfigureAwait(false) };

    Task<ConsoleFileImportPreview> PreviewAsync(byte[] bytes, string fileName, CancellationToken cancellationToken = default, string? sourceLayer = null);

    Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(
        string query, string authorityBinding, CancellationToken cancellationToken = default);

    Task<ConsoleFileImportResult> ImportAsync(
        ConsoleFileImportCommand command,
        CancellationToken cancellationToken = default);

    Task<ConsoleFileImportResult> ReadImportJobAsync(ConsoleFileImportResult pending, CancellationToken cancellationToken = default);
}
