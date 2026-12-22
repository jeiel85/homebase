using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace LocalOpsBot.Tray.Services;

/// <summary>
/// Connects the Tray to one of the Agent's named pipes and makes sure it is the Agent's (issue #78, pipe squatting).
/// Another local account — or malware running as this user — could create a pipe of the same name while the Agent
/// restarts; the Tray would then hand it toasts and window titles and answer its <c>approval.ask</c>. So:
/// <list type="bullet">
///   <item>the client asks for <see cref="TokenImpersonationLevel.Identification"/>: the default lets the server act as
///   this user, and the Agent never impersonates anyone;</item>
///   <item>after connecting, the pipe's owner must be LocalSystem or Administrators. The Agent runs as LocalSystem, whose
///   objects are owned by Administrators (checked on an installed Agent); a non-elevated process can't give its pipe
///   either owner, so a squatter's pipe is refused and the connection fails like an Agent that isn't running.</item>
/// </list>
/// A Debug build also accepts a pipe owned by this user, for an Agent run from the IDE without elevation.
/// </summary>
internal static class AgentPipe
{
    /// <summary>The pipe is there but does not admit this Windows user (M-107).</summary>
    public sealed class DeniedException(string name, Exception inner)
        : UnauthorizedAccessException($"Pipe {name} does not admit this Windows user.", inner);

#if DEBUG
    private const bool AllowOwnPipes = true;
#else
    private const bool AllowOwnPipes = false;
#endif

    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private static readonly TimeSpan WarnEvery = TimeSpan.FromMinutes(5);
    private static readonly object WarnGate = new();
    private static DateTime _lastWarned = DateTime.MinValue;

    /// <summary>Connects to <paramref name="name"/> and checks its owner; throws like a failed connect when it isn't the Agent's.</summary>
    public static async Task<NamedPipeClientStream> ConnectAsync(string name, PipeDirection direction, int timeoutMs, CancellationToken ct)
    {
        var pipe = new NamedPipeClientStream(".", name, direction, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            try { await pipe.ConnectAsync(timeoutMs, ct); }
            catch (UnauthorizedAccessException ex) { throw new DeniedException(name, ex); }
            var owner = OwnerOf(pipe);
            using var me = WindowsIdentity.GetCurrent();
            if (!IsTrustedOwner(owner, me.User, AllowOwnPipes))
            {
                WarnThrottled(name, owner);
                throw new UnauthorizedAccessException($"Pipe {name} is not the Agent's (owner {owner?.Value ?? "unknown"}).");
            }
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    /// <summary>The pipe's owner, or null when it can't be read (that counts as untrusted).</summary>
    internal static SecurityIdentifier? OwnerOf(PipeStream pipe)
    {
        try
        {
            return pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException
                                       or PrivilegeNotHeldException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal static bool IsTrustedOwner(SecurityIdentifier? owner, SecurityIdentifier? self, bool allowSelf) =>
        owner is not null
        && (owner == LocalSystem || owner == Administrators || (allowSelf && self is not null && owner == self));

    private static void WarnThrottled(string name, SecurityIdentifier? owner)
    {
        lock (WarnGate)
        {
            var now = DateTime.UtcNow;
            if (now - _lastWarned < WarnEvery) return;
            _lastWarned = now;
        }
        TrayLog.Warn("pipe", $"Refused pipe {name}: owned by {owner?.Value ?? "an unreadable owner"}, not the Agent "
                             + "(LocalSystem/Administrators). Another program may have taken the name while the Agent restarted.");
    }
}
