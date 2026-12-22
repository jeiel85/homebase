using System.Security.Principal;
using System.Text.Json.Nodes;

namespace LocalOpsBot.Tray.Services;

/// <summary>
/// Persists the <c>notificationForwarding.enabled</c> flag to the Agent's admin-owned config via
/// <see cref="ElevatedConfig"/> (in-process JSON edit + one elevated copy + Agent restart).
/// </summary>
internal static class NotificationForwardingConfigurator
{
    /// <summary>
    /// Sets <c>notificationForwarding.enabled</c> and restarts the Agent so it (un)wires the pipe
    /// server. Returns <c>true</c> once applied; <c>false</c> if the user declined the UAC prompt.
    /// Throws if the existing config can't be read (so it is never clobbered).
    /// </summary>
    public static async Task<bool> SetEnabledAsync(bool enabled)
    {
        var root = await ElevatedConfig.ReadAsync();
        using (var me = WindowsIdentity.GetCurrent())
            Change(root, enabled, me.User?.Value);
        return await ElevatedConfig.WriteAsync(root);
    }

    /// <summary>
    /// The change itself. Turning it on also registers <paramref name="userSid"/> as the PC's Homebase user when there is
    /// none, which is who the Agent then takes notifications from (M-107); a registered user is never replaced here.
    /// </summary>
    internal static void Change(JsonObject root, bool enabled, string? userSid)
    {
        if (enabled && userSid is not null && string.IsNullOrWhiteSpace(ElevatedConfig.GetString(root, "mobile", "userSid")))
            ElevatedConfig.SetValue(root, "mobile", "userSid", userSid);

        if (root["notificationForwarding"] is not JsonObject forwarding)
        {
            forwarding = new JsonObject();
            root["notificationForwarding"] = forwarding;
        }
        forwarding["enabled"] = enabled;
        // First time the section is created, default to forwarding everything except an explicit
        // block list, so an enabled feature has sensible behaviour without further config.
        forwarding["mode"] ??= "BlockList";
        // Default masking ON: redact OTP codes, passwords and tokens before a notification leaves
        // the machine. Only sets the default when absent, so an explicit user choice is preserved.
        forwarding["maskingEnabled"] ??= true;
    }
}
