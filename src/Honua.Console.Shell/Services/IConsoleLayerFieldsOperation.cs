using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleLayerFieldsOperation
{
    Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default);

    // An empty coded-value list clears the domain.
    Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
        int layerId,
        string fieldName,
        string domainName,
        IReadOnlyList<ConsoleCodedValue> codedValues,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = "Unsupported",
            Detail = "Coded-value domain authoring is not implemented by this provider.",
        });

    // The default body only forwards coded values so older implementations still compile. The live client rejects a default-value change as unsupported.
    Task<ConsoleSetDomainResult> SetDomainAsync(
        int layerId,
        ConsoleDomainAuthoring authoring,
        CancellationToken cancellationToken = default) =>
        SetCodedValueDomainAsync(
            layerId,
            authoring.FieldName,
            authoring.DomainName ?? authoring.FieldName,
            authoring.Kind == ConsoleDomainKind.CodedValue ? authoring.CodedValues : [],
            cancellationToken);

    Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
        int layerId,
        string fieldName,
        string? alias,
        bool hidden,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = "Unsupported",
            Detail = "Field configuration updates are not implemented by this provider.",
        });

    async Task<ConsoleSetDomainResult> SetFieldsConfigurationAsync(
        int layerId,
        IReadOnlyList<ConsoleFieldConfigurationChange> changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return new() { Succeeded = true, State = "Unchanged", Detail = "No field changes to save." };
        }

        ConsoleSetDomainResult? last = null;
        foreach (var change in changes)
        {
            last = await SetFieldConfigurationAsync(layerId, change.FieldName, change.Alias, change.Hidden, cancellationToken)
                .ConfigureAwait(false);
            if (!last.Succeeded)
            {
                return last;
            }
        }

        return changes.Count == 1 && last is not null
            ? last
            : new() { Succeeded = true, State = "Updated", Detail = $"Updated {changes.Count} field(s)." };
    }

    Task<ConsoleSyncSchemaResult> SyncSchemaAsync(
        int layerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleSyncSchemaResult.NotSupported(
            "This Honua server connection does not expose schema sync yet."));
}
