using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// Per-service routes take the layer's index in that service; the storage display route takes the storage layer id.
public sealed record ConsoleLayerSettingsAddress(int StorageLayerId, string? ServiceName, ServiceLayerIndex? ServiceLayerIndex)
{
    public bool HasService => !string.IsNullOrWhiteSpace(ServiceName) && ServiceLayerIndex is not null;
}

// A null member keeps the stored value, and an empty GlobalIdField, EndTimeField or TrackIdField clears it.
// A change names either a service and its layer index, or (without a FeatureServer) the storage layer id.
public sealed record ConsoleLayerEditingChange
{
    public required string ServiceName { get; init; }

    public ServiceLayerIndex? ServiceLayerIndex { get; init; }

    public int? StorageLayerId { get; init; }

    public string? GlobalIdField { get; init; }

    public bool? SupportsAttachments { get; init; }

    public bool? AllowCreate { get; init; }

    public bool? AllowUpdate { get; init; }

    public bool? AllowDelete { get; init; }

    public double? MinScale { get; init; }

    public double? MaxScale { get; init; }

    public bool ClearMinScale { get; init; }

    public bool ClearMaxScale { get; init; }

    public string? DisplayField { get; init; }

    public bool ClearDisplayField { get; init; }

    public string? TimeField { get; init; }

    public bool ClearTimeField { get; init; }

    public string? EndTimeField { get; init; }

    public string? TrackIdField { get; init; }

    public bool HasEditingChanges =>
        GlobalIdField is not null
        || SupportsAttachments.HasValue
        || AllowCreate.HasValue
        || AllowUpdate.HasValue
        || AllowDelete.HasValue;

    public bool HasDisplayChanges =>
        MinScale.HasValue
        || MaxScale.HasValue
        || ClearMinScale
        || ClearMaxScale
        || DisplayField is not null
        || ClearDisplayField;

    public bool HasTimeChanges => TimeField is not null || ClearTimeField || EndTimeField is not null || TrackIdField is not null;

    public int ChangedSettingCount => new[]
    {
        GlobalIdField is not null,
        SupportsAttachments.HasValue,
        AllowCreate.HasValue,
        AllowUpdate.HasValue,
        AllowDelete.HasValue,
        MinScale.HasValue || ClearMinScale,
        MaxScale.HasValue || ClearMaxScale,
        DisplayField is not null || ClearDisplayField,
        TimeField is not null || ClearTimeField,
        EndTimeField is not null,
        TrackIdField is not null,
    }.Count(isChanged => isChanged);

    public bool HasService => !string.IsNullOrWhiteSpace(ServiceName) && ServiceLayerIndex is not null;
}

public sealed record ConsoleLayerSettingsSnapshot
{
    public bool Hydrated { get; init; }

    public bool EditingHydrated { get; init; }

    public bool DisplayHydrated { get; init; }

    public string? Detail { get; init; }

    public int LayerId { get; init; }

    public string? ServiceName { get; init; }

    public double? MinScale { get; init; }

    public double? MaxScale { get; init; }

    public string? DisplayField { get; init; }

    public string? TimeField { get; init; }

    public string? EndTimeField { get; init; }

    public string? TrackIdField { get; init; }

    public string? GlobalIdField { get; init; }

    public bool? SupportsAttachments { get; init; }

    public bool? AllowCreate { get; init; }

    public bool? AllowUpdate { get; init; }

    public bool? AllowDelete { get; init; }

    public static ConsoleLayerSettingsSnapshot Unavailable(string? detail = null) => new()
    {
        Hydrated = false,
        EditingHydrated = false,
        DisplayHydrated = false,
        Detail = detail,
    };
}

public sealed record ConsoleSetLayerMetadataResult : ConsoleOperationResult<ConsoleSetLayerMetadataResult>;
