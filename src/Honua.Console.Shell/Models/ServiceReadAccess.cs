namespace Honua.Console.Shell.Models;

public static class ServiceReadAccess
{
    private const string Anyone = "anyone, no sign-in";
    private const string AnySignedInUser = "any signed-in user";

    public static string Describe(ServiceSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings switch
        {
            { Bound: false } => "not read from honua-server",
            { HasAccessPolicy: false } => "no service policy, so each layer's own policy applies; without one, any signed-in user",
            { AllowAnonymous: true } => Anyone,
            { AllowedRoles.Count: > 0 } => $"only these roles: {string.Join(", ", settings.AllowedRoles)}",
            _ => AnySignedInUser,
        };
    }

    public static string Describe(PublishVisibility visibility) => visibility switch
    {
        PublishVisibility.Public => Anyone,
        PublishVisibility.Org => AnySignedInUser,
        _ => "admin role only",
    };

    public static bool IsWidenedBy(this ServiceSettingsView settings, PublishVisibility visibility) => visibility switch
    {
        PublishVisibility.Public => !settings.AllowAnonymous,
        PublishVisibility.Org => settings.AllowedRoles.Count > 0
            && (!settings.AllowAnonymous || settings.ReadRolesLimitWrites()),
        _ => false,
    };

    // honua-server applies the read roles to writes while the service has no write roles of its own.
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
            PublishVisibility.Org when settings.AllowedRoles.Count > 0 =>
                "This service has no write roles, so its read roles also limit writes. This change removes that limit on writes too.",
            PublishVisibility.Private =>
                "This service has no write roles, so this change also limits writes to the admin role.",
            _ => null,
        };
    }
}
