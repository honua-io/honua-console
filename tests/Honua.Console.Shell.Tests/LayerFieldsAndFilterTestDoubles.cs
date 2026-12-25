using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

internal sealed class FakeFieldsOperation : IConsoleLayerFieldsOperation
{
    private ConsoleLayerFields _state;

    public FakeFieldsOperation(ConsoleLayerFields initial) => _state = initial;

    public List<IReadOnlyList<ConsoleFieldConfigurationChange>> BatchUpdates { get; } = [];
    public List<ConsoleDomainAuthoring> DomainUpdates { get; } = [];
    public ConsoleSyncSchemaResult? SyncResult { get; init; }
    public ConsoleLayerField? AddFieldOnSync { get; init; }
    public bool FailsReads { get; set; }

    // Stores what was sent, and its answer does not arrive.
    public bool LosesAnswers { get; set; }

    private ConsoleSetDomainResult Answer(string detail) => LosesAnswers
        ? new() { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail }
        : new() { Succeeded = true, State = "Updated", Detail = detail };

    public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(FailsReads ? ConsoleLayerFields.Unbound("The server did not answer.") : _state);

    public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
        int layerId, ConsoleCodedValueDomainChange change, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });

    public Task<ConsoleSetDomainResult> SetDomainAsync(
        int layerId, ConsoleDomainAuthoring authoring, CancellationToken cancellationToken = default)
    {
        DomainUpdates.Add(authoring);
        _state = _state with
        {
            Fields = _state.Fields.Select(f => f.Name == authoring.FieldName
                ? f with
                {
                    DomainKind = authoring.Kind,
                    DomainName = authoring.DomainName,
                    CodedValues = authoring.CodedValues,
                    RangeMin = authoring.RangeMin,
                    RangeMax = authoring.RangeMax,
                    MergePolicy = authoring.MergePolicy,
                    SplitPolicy = authoring.SplitPolicy,
                    DefaultValueText = authoring.DefaultValueIntent switch
                    {
                        ConsoleDefaultValueIntent.Set => authoring.DefaultValueText,
                        ConsoleDefaultValueIntent.Clear => null,
                        _ => f.DefaultValueText,
                    },
                }
                : f).ToArray(),
        };
        return Task.FromResult(Answer("Domain saved."));
    }

    public Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
        int layerId, ConsoleFieldConfigurationChange change, CancellationToken cancellationToken = default) =>
        SetFieldsConfigurationAsync(layerId, [change], cancellationToken);

    public Task<ConsoleSetDomainResult> SetFieldsConfigurationAsync(
        int layerId, IReadOnlyList<ConsoleFieldConfigurationChange> changes, CancellationToken cancellationToken = default)
    {
        BatchUpdates.Add(changes);
        var map = changes.ToDictionary(c => c.FieldName, StringComparer.Ordinal);
        _state = _state with
        {
            Fields = _state.Fields.Select(f => map.TryGetValue(f.Name, out var change)
                ? f with
                {
                    Alias = change.AliasChanged ? change.Alias?.Trim() is { Length: > 0 } alias ? alias : null : f.Alias,
                    Hidden = change.Hidden ?? f.Hidden,
                }
                : f).ToArray(),
        };
        return Task.FromResult(Answer($"Saved {changes.Count} field(s)."));
    }

    public Task<ConsoleSyncSchemaResult> SyncSchemaAsync(int layerId, CancellationToken cancellationToken = default)
    {
        if (AddFieldOnSync is { } added)
        {
            _state = _state with { Fields = [.. _state.Fields, added] };
        }

        return Task.FromResult(SyncResult ?? new ConsoleSyncSchemaResult { Succeeded = true, State = "Synced", Detail = "Up to date." });
    }
}

internal sealed class FakeFilterOperation : IConsoleLayerFilterOperation
{
    public string? SavedExpression { get; set; }
    public string SavedLanguage { get; set; } = "arcgis-sql";
    public (string Expression, string Language)? LastSave { get; private set; }
    public int ClearCalls { get; private set; }
    public bool FailsReads { get; set; }
    public bool LosesAnswers { get; init; }

    public Task<ConsoleLayerFilter> GetFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(FailsReads ? ConsoleLayerFilter.Unbound("The server did not answer.") : new ConsoleLayerFilter
        {
            Bound = true,
            LayerId = layerId,
            HasFilter = SavedExpression is not null,
            Expression = SavedExpression ?? string.Empty,
            Language = SavedLanguage,
        });

    public Task<ConsoleSetLayerFilterResult> SaveFilterAsync(
        int layerId, ConsoleLayerFilterDraft draft, CancellationToken cancellationToken = default)
    {
        SavedExpression = draft.Expression.Trim();
        SavedLanguage = draft.Language;
        LastSave = (SavedExpression, draft.Language);
        return Task.FromResult(LosesAnswers
            ? new ConsoleSetLayerFilterResult { IsOutcomeOpen = true, State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail }
            : new ConsoleSetLayerFilterResult { Succeeded = true, State = "Saved", Detail = "Filter saved." });
    }

    public Task<ConsoleSetLayerFilterResult> ClearFilterAsync(int layerId, CancellationToken cancellationToken = default)
    {
        ClearCalls++;
        SavedExpression = null;
        return Task.FromResult(new ConsoleSetLayerFilterResult { Succeeded = true, State = "Cleared", Detail = "Filter cleared." });
    }
}

internal sealed class DelegateHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public int CallCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        return respond(request, cancellationToken);
    }
}
