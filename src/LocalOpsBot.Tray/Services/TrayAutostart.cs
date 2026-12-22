using LocalOpsBot.Core.Commands;
using LocalOpsBot.Infrastructure.Windows;
using Microsoft.Win32;

namespace LocalOpsBot.Tray.Services;

/// <summary>
/// Whether this user's tray starts at sign-in (<see cref="TrayAutostartRegistry"/>). Toast forwarding runs in the tray,
/// so an entry turned off in Task Manager silently stops it after the next sign-in (issue #4), which is why the
/// dashboard and the Notifications tab warn about it.
/// </summary>
internal static class TrayAutostart
{
    public static AutostartState Read() => TrayAutostartRegistry.Read(Registry.CurrentUser);

    /// <summary>True only when the entry exists and the user turned it off (not when unknown or never registered).</summary>
    public static bool IsDisabled() => Read() == AutostartState.Disabled;
}
