using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

internal sealed class RelationshipsPage : IDisposable
{
    private readonly BunitContext _context = new();

    public RelationshipsPage(params ConsoleLayerRelationship[] stored)
        : this(new FakeFieldsOperation(ConsoleLayerFields.Unbound("No fields.")), stored)
    {
    }

    public RelationshipsPage(IConsoleLayerFieldsOperation fields, params ConsoleLayerRelationship[] stored)
    {
        _context.Services.AddSingleton(fields);
        if (stored.Length > 0) Server.Stored = stored;
        Browser = new(_context);
        _context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        _context.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(Server);
        Panel = _context.Render<LayerRelationshipsPanel>(parameters => parameters
            .Add(panel => panel.Layer, new OperateServiceLayer(5, "Parcels", "Polygon", "conn-1-layer-5", "parcels"))
            .Add(panel => panel.UnsavedCountChanged, count => UnsavedCount = count));
        Panel.WaitForElement("[data-relationship-row]");
    }

    public NumberCheckInterop Browser { get; }

    public StoredRelationships Server { get; } = new();

    public IRenderedComponent<LayerRelationshipsPanel> Panel { get; }

    public int UnsavedCount { get; private set; }

    public string Result => Panel.Find("[data-relationships-result]").TextContent;

    public IEnumerable<string?> Names => Panel.FindAll("[data-rel-name]").Select(input => input.GetAttribute("value"));

    public string ListChange => Panel.Find("[data-relationships-list-changed]").TextContent;

    public string RowChange => Panel.Find("[data-rel-changed-elsewhere]").TextContent;

    public string NotSaved => Panel.Find("[data-relationships-not-saved]").TextContent;

    public void Rename(string name) => Panel.Find("[data-rel-name]").Change(name);

    public void AddRow(string name)
    {
        Panel.Find("[data-rel-add]").Click();
        RenameLast(name);
    }

    public void RenameLast(string name) => Panel.FindAll("[data-rel-name]")[^1].Change(name);

    public void AssertHasNoListChange() => Assert.Empty(Panel.FindAll("[data-relationships-list-changed], [data-rel-changed-elsewhere]"));

    public void Save()
    {
        Panel.Find("[data-rel-save]").Click();
        Panel.WaitForElement("[data-relationships-result], [data-relationships-not-saved]");
    }

    public void OpenLayer(int layerId) => Panel.Render(parameters => parameters
        .Add(panel => panel.Layer, new OperateServiceLayer(layerId, "Roads", "Polyline", $"conn-1-layer-{layerId}", "roads")));

    public void Dispose() => _context.Dispose();
}

internal sealed class StoredRelationships : IConsoleLayerRelationshipsOperation
{
    public static readonly ConsoleLayerRelationship Owners = new()
    {
        Id = "rel-1",
        Name = "owners",
        RelatedLayerId = 5,
        Role = "origin",
        Cardinality = "one-to-many",
        OriginField = "id",
        DestinationField = "parcel",
        EsriRelationshipId = 7,
        Description = "Owners of a parcel",
        Composite = false,
    };

    public static readonly ConsoleLayerRelationship Permits = Owners with { Id = "rel-2", Name = "permits", EsriRelationshipId = 8 };

    public IReadOnlyList<ConsoleLayerRelationship> Stored { get; set; } = [Owners];

    public bool FailsReads { get; set; }

    // While set, reads of the list wait for it.
    public TaskCompletionSource? HeldRead { get; set; }

    // While set, saves are stored but wait for it before they are answered.
    public TaskCompletionSource? HeldAnswer { get; set; }

    // The list a confirmed save is answered with; the stored one by default.
    public Func<IReadOnlyList<ConsoleLayerRelationship>, IReadOnlyList<ConsoleLayerRelationship>?> AnsweredList { get; set; } = saved => saved;

    public bool LosesReadsAfterSave { get; set; }

    public bool LosesAnswers { get; set; }

    public bool StoresNothing { get; set; }

    // The server answers another storage id of a related layer with the primary one.
    public Dictionary<int, int> PrimaryLayerIds { get; } = [];

    public ConsoleSetRelationshipsResult? Refusal { get; set; }

    public List<IReadOnlyList<ConsoleLayerRelationship>> Saved { get; } = [];

    public async Task<ConsoleLayerRelationships> GetRelationshipsAsync(int layerId, CancellationToken cancellationToken = default)
    {
        if (HeldRead is { } held) await held.Task;
        return FailsReads
            ? ConsoleLayerRelationships.Unbound("The server did not answer.")
            : new ConsoleLayerRelationships { Bound = true, LayerId = layerId, Relationships = Stored };
    }

    public Task<ConsoleLayerForeignKeys> GetForeignKeysAsync(int layerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleLayerForeignKeys.Unsupported());

    public async Task<ConsoleSetRelationshipsResult> SetRelationshipsAsync(
        int layerId, IReadOnlyList<ConsoleLayerRelationship> relationships, CancellationToken cancellationToken = default)
    {
        Saved.Add(relationships);
        FailsReads |= LosesReadsAfterSave;
        if (Refusal is not null) return Refusal;
        var saved = AsStored(relationships);
        if (!StoresNothing) Stored = saved;
        if (HeldAnswer is { } held) await held.Task;
        return LosesAnswers
            ? new ConsoleSetRelationshipsResult { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail }
            : new ConsoleSetRelationshipsResult { Succeeded = true, State = "Updated", Detail = "Saved.", Stored = AnsweredList(saved) };
    }

    public ConsoleLayerRelationship[] AsStored(IEnumerable<ConsoleLayerRelationship> sent) =>
        [.. sent.Select(relationship => relationship with
        {
            RelatedLayerId = relationship.RelatedLayerId is { } id ? PrimaryLayerIds.GetValueOrDefault(id, id) : null,
            Role = string.IsNullOrWhiteSpace(relationship.Role) ? "origin" : relationship.Role,
            Composite = relationship.Composite ?? false,
        })];
}
