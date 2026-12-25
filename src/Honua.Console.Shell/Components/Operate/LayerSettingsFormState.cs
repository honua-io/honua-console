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
    public string? EndTimeField { get; set; }
    public string? TrackIdField { get; set; }

    public bool IsEditingRead { get; init; }
    public bool IsDisplayRead { get; init; }

    public bool LacksTimeField => TimeAware && Normalize(TimeField) is null;

    public static LayerSettingsFormState FromSnapshot(string serviceName, ConsoleLayerSettingsSnapshot snapshot) => new()
    {
        ServiceName = serviceName,
        IsEditingRead = snapshot.EditingHydrated,
        IsDisplayRead = snapshot.DisplayHydrated,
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
        EndTimeField = snapshot.EndTimeField,
        TrackIdField = snapshot.TrackIdField,
    };

    private object Entries => (
        (GlobalIdField, SupportsAttachments, AllowCreate, AllowUpdate, AllowDelete),
        (MinScale, MaxScale, DisplayField),
        (TimeAware, TimeField, EndTimeField, TrackIdField));

    public bool HasSameEntriesAs(LayerSettingsFormState other) => Entries.Equals(other.Entries);

    public LayerSettingsFormState Clone() => (LayerSettingsFormState)MemberwiseClone();

    // Follows the newly read values, except where the operator or the unconfirmed save departed from the last read.
    public LayerSettingsFormState KeepEdits(LayerSettingsFormState lastRead, LayerSettingsFormState submitted, LayerSettingsFormState stored)
    {
        var isTimeUnread = !lastRead.IsDisplayRead && !lastRead.TimeAware && !TimeAware;
        var (timeAware, timeField) = isTimeUnread ? (stored.TimeAware, stored.TimeField) : Keep(state => (state.TimeAware, state.TimeField));
        var kept = new LayerSettingsFormState
        {
            ServiceName = ServiceName,
            IsEditingRead = stored.IsEditingRead,
            IsDisplayRead = stored.IsDisplayRead,
            GlobalIdField = Keep(state => state.GlobalIdField),
            SupportsAttachments = Keep(state => state.SupportsAttachments),
            AllowCreate = Keep(state => state.AllowCreate),
            AllowUpdate = Keep(state => state.AllowUpdate),
            AllowDelete = Keep(state => state.AllowDelete),
            MinScale = Keep(state => state.MinScale),
            MaxScale = Keep(state => state.MaxScale),
            DisplayField = Keep(state => state.DisplayField),
            TimeAware = timeAware,
            TimeField = timeField,
            EndTimeField = Keep(state => state.EndTimeField),
            TrackIdField = Keep(state => state.TrackIdField),
        };
        return kept.FillUnreadEntries(lastRead, stored);

        T Keep<T>(Func<LayerSettingsFormState, T> member) =>
            Equals(member(this), member(lastRead)) && Equals(member(submitted), member(lastRead)) ? member(stored) : member(this);
    }

    public ConsoleLayerEditingChange BuildChange(LayerSettingsChangeContext context)
    {
        var form = FillUnreadEntries(context.Baseline, context.Baseline);
        var (minScale, clearMinScale) = DiffScale(form.MinScale, context.Baseline.MinScale);
        var (maxScale, clearMaxScale) = DiffScale(form.MaxScale, context.Baseline.MaxScale);
        var (displayField, clearDisplay) = DiffOptionalString(form.DisplayField, context.Baseline.DisplayField);
        var (timeField, clearTime) = DiffOptionalString(
            form.TimeAware ? form.TimeField : null,
            context.Baseline.TimeAware ? context.Baseline.TimeField : null);

        var change = new ConsoleLayerEditingChange
        {
            ServiceName = string.Empty,
            MinScale = minScale,
            MaxScale = maxScale,
            ClearMinScale = clearMinScale,
            ClearMaxScale = clearMaxScale,
            DisplayField = displayField,
            ClearDisplayField = clearDisplay,
            TimeField = timeField,
            ClearTimeField = clearTime,
            EndTimeField = DiffClearable(form.EndTimeField, context.Baseline.EndTimeField),
            TrackIdField = DiffClearable(form.TrackIdField, context.Baseline.TrackIdField),
        };
        return context.HasFeatureServer
            ? change with
            {
                ServiceName = form.ServiceName,
                ServiceLayerIndex = context.Address.ServiceLayerIndex,
                GlobalIdField = DiffClearable(form.GlobalIdField, context.Baseline.GlobalIdField),
                SupportsAttachments = DiffValue(form.SupportsAttachments, context.Baseline.SupportsAttachments),
                AllowCreate = DiffValue(form.AllowCreate, context.Baseline.AllowCreate),
                AllowUpdate = DiffValue(form.AllowUpdate, context.Baseline.AllowUpdate),
                AllowDelete = DiffValue(form.AllowDelete, context.Baseline.AllowDelete),
            }
            : change with { StorageLayerId = context.Address.StorageLayerId };
    }

    // The rule for empty entries: an empty entry means "clear" only if its group was read when the entry was made.
    // The page shows it as "(unchanged)" otherwise, and it follows the known value.
    private LayerSettingsFormState FillUnreadEntries(LayerSettingsFormState lastRead, LayerSettingsFormState known)
    {
        var form = Clone();
        if (!lastRead.IsEditingRead)
        {
            form.GlobalIdField = Normalize(GlobalIdField) ?? known.GlobalIdField;
            form.SupportsAttachments ??= known.SupportsAttachments;
            form.AllowCreate ??= known.AllowCreate;
            form.AllowUpdate ??= known.AllowUpdate;
            form.AllowDelete ??= known.AllowDelete;
        }

        if (!lastRead.IsDisplayRead)
        {
            form.DisplayField = Normalize(DisplayField) ?? known.DisplayField;
            form.MinScale ??= known.MinScale;
            form.MaxScale ??= known.MaxScale;
        }

        return form;
    }

    private static T? DiffValue<T>(T? current, T? baseline)
        where T : struct =>
        Equals(current, baseline) ? null : current;

    // Null keeps the stored value, and an empty string clears it.
    private static string? DiffClearable(string? current, string? baseline) =>
        DiffOptionalString(current, baseline) is { Clear: false } diff ? diff.Value : string.Empty;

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

internal sealed record UnconfirmedLayerSettings(ConsoleLayerEditingChange Change, LayerSettingsFormState Submitted)
{
    public bool IsSettledBy(ConsoleLayerSettingsSnapshot stored) =>
        (stored.EditingHydrated || !Change.HasEditingChanges)
        && (stored.DisplayHydrated || !(Change.HasDisplayChanges || Change.HasTimeChanges));
}

internal sealed record LayerSettingsChangeContext
{
    public required ConsoleLayerSettingsAddress Address { get; init; }
    public required LayerSettingsFormState Baseline { get; init; }
    public required bool HasFeatureServer { get; init; }
}
