using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Logging;

namespace LocalOpsBot.Agent.Services;

/// <summary>
/// The accounts (and groups) in this PC's Administrators group. The Tray runs without elevation, and in such a process the
/// Administrators group only counts for denying, so a pipe that should admit an administrator's Tray has to name the account.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LocalAdministrators
{
    private const int MaxPreferredLength = -1;

    /// <summary>Empty when Windows does not say.</summary>
    public static IReadOnlyList<SecurityIdentifier> Members(ILogger logger)
    {
        try
        {
            // The group's name depends on the Windows language; its SID does not.
            var name = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Translate(typeof(NTAccount)).Value;
            var error = NetLocalGroupGetMembers(null, name[(name.LastIndexOf('\\') + 1)..], 0, out var buffer, MaxPreferredLength, out var count, out _, IntPtr.Zero);
            try
            {
                if (error != 0) throw new Win32Exception(error);
                // Level 0: an array of pointers to SIDs, so no account name (or domain controller) is looked up.
                return Enumerable.Range(0, count).Select(i => new SecurityIdentifier(Marshal.ReadIntPtr(buffer, i * IntPtr.Size))).ToList();
            }
            finally
            {
                if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IdentityNotMappedException or SystemException)
        {
            logger.LogWarning(ex, "The members of the local Administrators group could not be read.");
            return [];
        }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int NetLocalGroupGetMembers(string? server, string group, int level, out IntPtr buffer,
        int preferredLength, out int read, out int total, IntPtr resume);

    [DllImport("netapi32.dll", ExactSpelling = true)]
    private static extern int NetApiBufferFree(IntPtr buffer);
}
