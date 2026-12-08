namespace Honua.Console.Shell.Services;

public sealed record ConsoleFeatureOffNotice(string Title, string Message);

// What an operator reads on a page whose feature the server configuration leaves switched off.
public static class ConsoleFeatureOffNotices
{
    private const string NotTurnedOn = "This feature is not turned on for this install.";

    private static readonly IReadOnlyDictionary<string, ConsoleFeatureOffNotice> NoticeByCapability =
        new Dictionary<string, ConsoleFeatureOffNotice>(StringComparer.OrdinalIgnoreCase)
        {
            [ConsoleCapabilityKeys.RealtimeAlerting] = Notice(
                "Alert rules are not turned on",
                "Alert rules watch live feature streams and raise geofence, threshold and dwell alerts.",
                "set Alerts:Enabled and Capabilities:Experimental:alerts.geofence:Enabled to true"),
            [ConsoleCapabilityKeys.DisconnectedSync] = Notice(
                "Disconnected sync review is not turned on",
                "Disconnected sync review resolves conflicts between edits made offline on field devices and the server copy.",
                "set Capabilities:Experimental:sync.offline:Enabled to true"),
            [ConsoleCapabilityKeys.CrossEnvironmentPromotion] = Notice(
                "Cross-environment releases are not turned on",
                "Cross-environment releases promote metadata, service and layer changes from one environment to the next, such as staging to production.",
                "add a deploy target under ControlPlane:DeployTargets"),
        };

    public static ConsoleFeatureOffNotice For(string capabilityKey) =>
        NoticeByCapability.TryGetValue(capabilityKey, out var notice)
            ? notice
            : new(
                "This feature is not turned on",
                $"{NotTurnedOn} Ask an administrator to turn it on in the server configuration, then restart the server and refresh this page.");

    private static ConsoleFeatureOffNotice Notice(string title, string whatItDoes, string howToTurnOn) =>
        new(title, $"{whatItDoes} {NotTurnedOn} To turn it on, {howToTurnOn} in the server configuration, then restart the server and refresh this page.");
}
