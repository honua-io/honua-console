namespace Honua.Console.Shell.Models;

public enum ApprovalTicketType
{
    Other,

    PublishData,

    DataImport,

    ServerUpgrade,

    AccessConfig,

    CatalogChange,

    Deliverable,
}

public static class ApprovalTicketPresentation
{
    public static string Label(ApprovalTicketType type) => type switch
    {
        ApprovalTicketType.PublishData => "Publish / update data",
        ApprovalTicketType.DataImport => "Import data",
        ApprovalTicketType.ServerUpgrade => "Server upgrade",
        ApprovalTicketType.AccessConfig => "Admin config change",
        ApprovalTicketType.CatalogChange => "Folder / catalog change",
        ApprovalTicketType.Deliverable => "Deliverable request",
        _ => "Other",
    };

    public static string Description(ApprovalTicketType type) => type switch
    {
        ApprovalTicketType.PublishData =>
            "Promote metadata, services, and layers across environments as a governed, rollback-able release.",
        ApprovalTicketType.DataImport =>
            "Import an agent-proposed dataset into the catalog — review provenance, profile, and validation before it runs.",
        ApprovalTicketType.ServerUpgrade =>
            "Upgrade (or roll back) the target Honua server version through a governed deploy operation.",
        ApprovalTicketType.AccessConfig =>
            "Change access, identity, or server/service configuration through a governed admin operation.",
        ApprovalTicketType.CatalogChange =>
            "Organise the catalog: create, rename, or delete folders, or move services between them.",
        ApprovalTicketType.Deliverable =>
            "Author and publish an agent-proposed deliverable — a map, analysis, dashboard, or app — reviewing the plan, preview, and risk before it runs.",
        _ => "Agent-proposed operations that do not map onto a known GIS-desk ticket type.",
    };

    public static ApprovalTicketType Classify(ConsoleProposalSummary proposal) => Classify(proposal.Kind);

    // The list projection carries no operation id, so a folder change is recognised only once its detail is read.
    public static ApprovalTicketType Classify(ConsoleProposalKind kind, string? operationId) =>
        kind == ConsoleProposalKind.AdminConfigChange && IsCatalogOperation(operationId)
            ? ApprovalTicketType.CatalogChange
            : Classify(kind);

    private static bool IsCatalogOperation(string? operationId) =>
        operationId is not null
        && (operationId.StartsWith("folder.", StringComparison.Ordinal) || operationId == "service.move");

    public static ApprovalTicketType Classify(ConsoleProposalKind kind) => kind switch
    {
        ConsoleProposalKind.MetadataRelease => ApprovalTicketType.PublishData,
        ConsoleProposalKind.Seed => ApprovalTicketType.PublishData,
        ConsoleProposalKind.ServicePublish => ApprovalTicketType.PublishData,
        ConsoleProposalKind.DataImport => ApprovalTicketType.DataImport,
        ConsoleProposalKind.Deploy => ApprovalTicketType.ServerUpgrade,
        ConsoleProposalKind.AdminConfigChange => ApprovalTicketType.AccessConfig,
        ConsoleProposalKind.Map => ApprovalTicketType.Deliverable,
        ConsoleProposalKind.Analysis => ApprovalTicketType.Deliverable,
        ConsoleProposalKind.Dashboard => ApprovalTicketType.Deliverable,
        ConsoleProposalKind.App => ApprovalTicketType.Deliverable,
        _ => ApprovalTicketType.Other,
    };
}

public sealed record ApprovalInboxItem(
    ApprovalTicketType TicketType,
    ConsoleProposalSummary Proposal)
{
    public string ProposalId => Proposal.ProposalId;

    public ConsoleProposalSource Source => Proposal.Source;

    public bool IsAwaitingApproval => Proposal.IsAwaitingApproval;
}

public sealed record ApprovalInboxSnapshot(IReadOnlyList<ApprovalInboxItem> Items)
{
    public static ApprovalInboxSnapshot Empty { get; } = new([]);

    public int AwaitingApprovalCount => Items.Count(item => item.IsAwaitingApproval);

    public int TotalCount => Items.Count;

    public IReadOnlyList<ApprovalTicketType> PresentTicketTypes =>
        Items.Select(item => item.TicketType).Distinct().OrderBy(type => (int)type).ToArray();

    public IReadOnlyList<ApprovalInboxItem> ForTicketType(ApprovalTicketType type) =>
        Items.Where(item => item.TicketType == type).ToArray();

    public IReadOnlyList<ConsoleProposalSource> PresentSources =>
        Items.Select(item => item.Source).Distinct().OrderBy(source => (int)source).ToArray();
}

public sealed record ApprovalRequester(string Name, string Channel);

public static class ApprovalInboxPresentation
{
    private const string NotReported = "Not reported";

    private const string NameNotReported = "Name not reported";

    public static string PartialMessage(string? message) => string.IsNullOrWhiteSpace(message)
        ? "Some proposal sources could not be read. This queue is incomplete." : message;

    public static bool IsReportedTime(DateTimeOffset at) => at != DateTimeOffset.UnixEpoch && at != DateTimeOffset.MinValue;

    public static string WaitingFor(DateTimeOffset since, DateTimeOffset now)
    {
        var waited = now - since;
        if (waited < TimeSpan.FromMinutes(1)) return "under 1 min";
        if (waited < TimeSpan.FromHours(1)) return $"{(int)waited.TotalMinutes} min";
        return waited < TimeSpan.FromDays(1) ? $"{(int)waited.TotalHours} h" : $"{(int)waited.TotalDays} d";
    }

    public static string WaitingSentence(int awaiting) => awaiting switch
    {
        0 => "No proposals waiting.",
        1 => "1 proposal waiting.",
        _ => $"{awaiting} proposals waiting.",
    };

    public static string Results(int shown, int total) =>
        shown == 0 ? "No results" : $"Results 1 to {shown} (out of {total})";

    public static ApprovalRequester Requester(ConsoleProposalSummary proposal)
    {
        var personId = Reported(proposal.RequestedBy);
        var agentId = Reported(proposal.RequestedByAgent);
        var person = DisplayName(proposal.RequestedByName, personId);
        var agent = DisplayName(proposal.RequestedByAgentName, agentId);
        if (agent is null) return new(person ?? NotReported, person is null ? "Requester not reported" : "Person");
        if (person is null) return new(agent, "Agent · person not reported");
        return new(agent, string.Equals(agentId, personId, StringComparison.Ordinal) ? "Agent" : $"Agent · on behalf of {person}");
    }

    // A reported actor reads by its display name; its raw id is shown only where identifiers are listed.
    public static string? DisplayName(string? name, string? actorId) =>
        Reported(actorId) is null ? null : Reported(name) ?? NameNotReported;

    private static string? Reported(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
