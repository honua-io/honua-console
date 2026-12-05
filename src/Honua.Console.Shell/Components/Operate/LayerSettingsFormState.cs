using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Components.Operate;

internal sealed class LayerSettingsFormState
{
    public string ServiceName { get; set; } = string.Empty;
    public string? GlobalIdField { get; set; }
    public bool? SupportsAttachments { get; set; }
    public bool? AllowCreate { get; set; }
    public bool? AllowUpdate { get; set; }
    public bool? AllowDelete { get; set; }
    public double? MinScale { get; set; }
    public double? MaxScale { get; set; }
    public string? DisplayField { get; set; }
    public bool TimeAware { get; set; }
    public string? TimeField { get; set; }

    public static LayerSettingsFormState FromSnapshot(string serviceName, ConsoleLayerSettingsSnapshot snapshot) => new()
    {
        ServiceName = serviceName,
        GlobalIdField = snapshot.EditingHydrated ? snapshot.GlobalIdField : null,
        SupportsAttachments = snapshot.EditingHydrated ? (snapshot.SupportsAttachments ?? false) : null,
        AllowCreate = snapshot.EditingHydrated ? (snapshot.AllowCreate ?? false) : null,
        AllowUpdate = snapshot.EditingHydrated ? (snapshot.AllowUpdate ?? false) : null,
        AllowDelete = snapshot.EditingHydrated ? (snapshot.AllowDelete ?? false) : null,
        MinScale = snapshot.DisplayHydrated ? snapshot.MinScale : null,
        MaxScale = snapshot.DisplayHydrated ? snapshot.MaxScale : null,
        DisplayField = snapshot.DisplayHydrated ? snapshot.DisplayField : null,
        TimeAware = !string.IsNullOrWhiteSpace(snapshot.TimeField),
        TimeField = snapshot.TimeField,
    };

    public LayerSettingsFormState Clone() => new()
    {
        ServiceName = ServiceName,
        GlobalIdField = GlobalIdField,
        SupportsAttachments = SupportsAttachments,
        AllowCreate = AllowCreate,
        AllowUpdate = AllowUpdate,
        AllowDelete = AllowDelete,
        MinScale = MinScale,
        MaxScale = MaxScale,
        DisplayField = DisplayField,
        TimeAware = TimeAware,
        TimeField = TimeField,
    };

    public int CountChangesFrom(LayerSettingsFormState baseline) =>
        (string.Equals(ServiceName, baseline.ServiceName, StringComparison.Ordinal) ? 0 : 1)
        + (string.Equals(Normalize(GlobalIdField), Normalize(baseline.GlobalIdField), StringComparison.Ordinal) ? 0 : 1)
        + (SupportsAttachments == baseline.SupportsAttachments ? 0 : 1)
        + (AllowCreate == baseline.AllowCreate ? 0 : 1)
        + (AllowUpdate == baseline.AllowUpdate ? 0 : 1)
        + (AllowDelete == baseline.AllowDelete ? 0 : 1)
        + (MinScale == baseline.MinScale ? 0 : 1)
        + (MaxScale == baseline.MaxScale ? 0 : 1)
        + (string.Equals(Normalize(DisplayField), Normalize(baseline.DisplayField), StringComparison.Ordinal) ? 0 : 1)
        + (TimeAware == baseline.TimeAware && string.Equals(Normalize(TimeField), Normalize(baseline.TimeField), StringComparison.Ordinal) ? 0 : 1);

    public ConsoleLayerEditingChange BuildChange(LayerSettingsChangeContext context)
    {
        var (minScale, clearMinScale) = DiffScale(MinScale, context.Baseline.MinScale);
        var (maxScale, clearMaxScale) = DiffScale(MaxScale, context.Baseline.MaxScale);
        var (displayField, clearDisplay) = DiffOptionalString(DisplayField, context.Baseline.DisplayField);
        var (timeField, clearTime) = DiffOptionalString(
            TimeAware ? TimeField : null,
            context.Baseline.TimeAware ? context.Baseline.TimeField : null);

        return new ConsoleLayerEditingChange
        {
            ServiceName = context.HasFeatureServer ? ServiceName : string.Empty,
            ServiceLayerIndex = context.HasFeatureServer ? context.Address.ServiceLayerIndex : null,
            StorageLayerId = context.HasFeatureServer ? null : context.Address.StorageLayerId,
            GlobalIdField = context.HasFeatureServer ? ResolveGlobalId(context) : null,
            SupportsAttachments = context.HasFeatureServer ? SupportsAttachments : null,
            AllowCreate = context.HasFeatureServer ? AllowCreate : null,
            AllowUpdate = context.HasFeatureServer ? AllowUpdate : null,
            AllowDelete = context.HasFeatureServer ? AllowDelete : null,
            MinScale = minScale,
            MaxScale = maxScale,
            ClearMinScale = clearMinScale,
            ClearMaxScale = clearMaxScale,
            DisplayField = displayField,
            ClearDisplayField = clearDisplay,
            TimeField = timeField,
            ClearTimeField = clearTime,
        };
    }

    private string? ResolveGlobalId(LayerSettingsChangeContext context)
    {
        var current = Normalize(GlobalIdField);
        var original = Normalize(context.Baseline.GlobalIdField);
        return context.EditingHydrated && current is null && original is not null ? string.Empty : current;
    }

    private static (double? Value, bool Clear) DiffScale(double? current, double? baseline)
    {
        if (current == baseline) return (null, false);
        return current.HasValue ? (current, false) : (null, baseline.HasValue);
    }

    private static (string? Value, bool Clear) DiffOptionalString(string? current, string? baseline)
    {
        var next = Normalize(current);
        var prev = Normalize(baseline);
        if (string.Equals(next, prev, StringComparison.Ordinal)) return (null, false);
        return next is not null ? (next, false) : (null, prev is not null);
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed record LayerSettingsChangeContext
{
    public required ConsoleLayerSettingsAddress Address { get; init; }
    public required LayerSettingsFormState Baseline { get; init; }
    public required bool HasFeatureServer { get; init; }
    public required bool EditingHydrated { get; init; }
}
