namespace Honua.Console.Shell.Models;

// A mutable holder rather than an immutable record graph: the host component owns it for the lifetime of
// the flow and the step components bind into it in place.
public sealed class DataToPublishFlowState
{
    public DataSourceSelection Source { get; set; } = new();

    public ResourceStaging Resource { get; set; } = new();

    public List<string> EnabledProtocols { get; set; } = [];

    public string ServiceName { get; set; } = "service";

    public string? StyleId { get; set; }

    public ServiceSettingsView ReviewedSettings { get; private set; } =
        ServiceSettingsView.Unbound("service", "The service settings have not been read yet.");

    // Null keeps the service's current access.
    public PublishVisibility? Visibility { get; set; }

    public FlowStep Step { get; set; } = FlowStep.AddData;

    public string TargetService => PublishProtocolCatalog.ServiceNameFor(ServiceName);

    public IReadOnlyList<PublishProtocolPlan> PlannedPublications =>
        PublishProtocolCatalog.PlanPublications(ServiceName, EnabledProtocols);

    public IReadOnlyList<PublishProtocolPlan> ProtocolsTurningOn =>
        PublishProtocolCatalog.PlanPublications(ServiceName, TurnedOnIds);

    public IReadOnlyList<PublishProtocolPlan> ProtocolsTurningOff =>
        PublishProtocolCatalog.PlanPublications(ServiceName, TurnedOffIds);

    private IEnumerable<string> TurnedOnIds =>
        EnabledProtocols.Except(ReviewedSettings.EnabledProtocols, StringComparer.Ordinal);

    private IEnumerable<string> TurnedOffIds =>
        ReviewedSettings.EnabledProtocols.Except(EnabledProtocols, StringComparer.Ordinal);

    public void StartFrom(ServiceSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ReviewedSettings = settings;
        EnabledProtocols = [.. settings.EnabledProtocols];
        Visibility = null;
    }

    // Carries over only what the operator turned on or off, so protocols changed elsewhere stay as they are.
    public void ReviewAgain(ServiceSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnabledProtocols = settings.EnabledProtocols
            .Except(TurnedOffIds, StringComparer.Ordinal)
            .Union(TurnedOnIds, StringComparer.Ordinal)
            .ToList();
        ReviewedSettings = settings;
    }
}

public enum AddDataMode
{
    File,
    Table,
    RemoteService,
    ExistingResource,
}

public enum FlowStep
{
    AddData,
    Resource,
    Publish,
    Style,
    GoLive,
}

public enum PublishVisibility
{
    Private,
    Org,
    Public,
}

public sealed class DataSourceSelection
{
    public AddDataMode Mode { get; set; } = AddDataMode.File;

    public string? Reference { get; set; }
}

public sealed class ResourceStaging
{
    public string? ResourceId { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool LayerEnabled { get; set; } = true;
}
