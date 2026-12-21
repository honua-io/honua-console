namespace Honua.Console.Shell.Models;

public sealed record GoLiveStepResult(bool Succeeded, string State, string? Detail);

public sealed record GoLiveProtocolResult(PublishProtocolPlan Plan, GoLiveStepResult Result);

public sealed record GoLiveOutcome
{
    public required IReadOnlyList<GoLiveProtocolResult> Protocols { get; init; }

    public required IReadOnlyList<GoLiveProtocolResult> TurnedOff { get; init; }

    public required GoLiveStepResult Visibility { get; init; }

    public required GoLiveStepResult Layer { get; init; }

    public bool AllLive =>
        Layer.Succeeded && Visibility.Succeeded && Protocols.Concat(TurnedOff).All(protocol => protocol.Result.Succeeded);
}

// Without an outcome nothing was sent: the settings could not be read, or they differ from the reviewed ones.
public sealed record GoLiveAttempt(ServiceSettingsView Settings, GoLiveOutcome? Outcome);

// What Apply & publish was asked to do, captured when the operator clicks it so later edits to the flow
// cannot change a request already in flight.
public sealed record GoLiveIntent
{
    public required string ServiceName { get; init; }

    public required ServiceSettingsView ReviewedSettings { get; init; }

    public required IReadOnlyList<PublishProtocolPlan> Plans { get; init; }

    public required IReadOnlyList<PublishProtocolPlan> TurningOff { get; init; }

    public bool ChangesProtocols { get; init; }

    public PublishVisibility? Visibility { get; init; }

    public bool LayerEnabled { get; init; }

    public static GoLiveIntent From(DataToPublishFlowState flow) => new()
    {
        ServiceName = flow.TargetService,
        ReviewedSettings = flow.ReviewedSettings,
        Plans = flow.PlannedPublications,
        TurningOff = flow.ProtocolsTurningOff,
        ChangesProtocols = flow.ProtocolsTurningOn.Count > 0 || flow.ProtocolsTurningOff.Count > 0,
        Visibility = flow.Visibility,
        LayerEnabled = flow.Resource.LayerEnabled,
    };
}
