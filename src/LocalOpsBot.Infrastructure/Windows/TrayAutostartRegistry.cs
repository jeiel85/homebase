using System.Runtime.Versioning;
using LocalOpsBot.Core.Commands;
using Microsoft.Win32;

namespace LocalOpsBot.Infrastructure.Windows;

/// <summary>
/// Whether the tray starts at sign-in. The installer registers <c>HKCU\…\CurrentVersion\Run</c> value
/// <c>Homebase.Tray</c> (setup.iss, setup.ps1, register-startup-tray.ps1). Turning the app off in
/// Task Manager › Startup apps (or Settings › Apps › Startup) does not remove that value; Windows
/// writes a 12-byte flag of the same name under <c>Explorer\StartupApproved\Run</c> whose first byte
/// is odd when disabled (0x03, 0x07) and even when enabled (0x02, 0x06; no flag also means enabled).
/// </summary>
[SupportedOSPlatform("windows")]
public static class TrayAutostartRegistry
{
    public const string ValueName = "Homebase.Tray";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <param name="userRoot">The user's registry root: HKCU, or <c>HKEY_USERS\&lt;SID&gt;</c> from the service.</param>
    public static AutostartState Read(RegistryKey userRoot)
    {
        try
        {
            using (var run = userRoot.OpenSubKey(RunKey))
            {
                if (run?.GetValue(ValueName) is null) return AutostartState.NotRegistered;
            }
            using var approved = userRoot.OpenSubKey(ApprovedKey);
            return approved?.GetValue(ValueName) is byte[] { Length: > 0 } flag && (flag[0] & 1) == 1
                ? AutostartState.Disabled
                : AutostartState.Enabled;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return AutostartState.Unknown;
        }
    }
}

/// <summary>
/// The Agent's view: the tray user's own registry, which Windows loads only while that user is signed in, and whose SID
/// is known once the phone connection was turned on (<c>mobile:userSid</c>). Otherwise unknown.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class UserTrayAutostartProbe(Func<string?> userSid) : ITrayAutostartProbe
{
    public AutostartState Read()
    {
        if (userSid() is not { } sid || string.IsNullOrWhiteSpace(sid)) return AutostartState.Unknown;
        try
        {
            using var root = Registry.Users.OpenSubKey(sid.Trim());
            return root is null ? AutostartState.Unknown : TrayAutostartRegistry.Read(root);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return AutostartState.Unknown;
        }
    }
}
