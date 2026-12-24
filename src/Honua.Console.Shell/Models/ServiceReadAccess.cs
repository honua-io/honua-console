namespace Honua.Console.Shell.Models;

public static class ServiceReadAccess
{
    public const string PolicyOnly =
        "This is the service policy only. Layer policies, role grants, shared groups, API key permissions and administrator or editor roles also decide who can read or edit.";

    public const string NoServicePolicy = "No service policy is set.";

    private const string EditingNotice = "Write roles: none set. This change can also affect editing.";

    public static string OfSaving(ServiceSettingsView edited) =>
        $"The service policy will be set to:\n{string.Join('\n', PolicyValues(edited))}\n\n{PolicyOnly}";

    public static IReadOnlyList<string> PolicyValues(ServiceSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return
        [
            $"Anonymous reading: {AnonymousReading(settings)}",
            $"Anonymous editing: {AnonymousEditing(settings)}",
            $"Read roles: {Roles(settings.AllowedRoles)}",
            $"Write roles: {Roles(settings.AllowedWriteRoles)}",
        ];
    }

    public static string AnonymousReading(ServiceSettingsView settings) => settings is { AllowAnonymous: true } ? "on" : "off";

    public static string AnonymousEditing(ServiceSettingsView settings) => settings is { AllowAnonymousWrite: true } ? "on" : "off";

    public static string Roles(IReadOnlyCollection<string> roles) => roles.Count == 0 ? "none set" : string.Join(", ", roles);

    public static string Describe(ServiceSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings switch
        {
            { Bound: false } => "Not read from honua-server.",
            { HasAccessPolicy: false } => NoServicePolicy,
            _ => $"Anonymous reading: {AnonymousReading(settings)} · Read roles: {Roles(settings.AllowedRoles)}",
        };
    }

    // The values GoLivePublisher sends for each choice.
    public static string Describe(PublishVisibility visibility) => visibility switch
    {
        PublishVisibility.Public => "Anonymous reading: on · Read roles: unchanged",
        PublishVisibility.Org => "Anonymous reading: off · Read roles: none set",
        _ => "Anonymous reading: off · Read roles: admin",
    };

    public static bool IsWidenedBy(this ServiceSettingsView settings, PublishVisibility visibility) => visibility switch
    {
        PublishVisibility.Public => !settings.AllowAnonymous,
        PublishVisibility.Org => settings.AllowedRoles.Count > 0
            && (!settings.AllowAnonymous || settings.ReadRolesLimitWrites()),
        _ => false,
    };

    private static bool ReadRolesLimitWrites(this ServiceSettingsView settings) =>
        !settings.AllowAnonymousWrite && settings.AllowedWriteRoles.Count == 0;

    public static string? WriteEffectOf(this ServiceSettingsView settings, PublishVisibility visibility)
    {
        if (!settings.ReadRolesLimitWrites())
        {
            return null;
        }

        return visibility switch
        {
            PublishVisibility.Org when settings.AllowedRoles.Count > 0 => EditingNotice,
            PublishVisibility.Private => EditingNotice,
            _ => null,
        };
    }
}
