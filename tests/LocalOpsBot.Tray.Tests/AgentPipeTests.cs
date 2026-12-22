using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using LocalOpsBot.Tray.Services;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>The Tray trusts only an Agent pipe owned by LocalSystem or Administrators (issue #78, pipe squatting).</summary>
public class AgentPipeTests
{
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SomeUser = new("S-1-5-21-1000000000-2000000000-3000000000-1001");
    private static readonly SecurityIdentifier OtherUser = new("S-1-5-21-1000000000-2000000000-3000000000-1002");

    [Fact]
    public void Only_LocalSystem_or_Administrators_own_the_Agent_pipe()
    {
        Assert.True(AgentPipe.IsTrustedOwner(LocalSystem, SomeUser, allowSelf: false));
        Assert.True(AgentPipe.IsTrustedOwner(Administrators, SomeUser, allowSelf: false));
        Assert.False(AgentPipe.IsTrustedOwner(OtherUser, SomeUser, allowSelf: false)); // another local account
        Assert.False(AgentPipe.IsTrustedOwner(SomeUser, SomeUser, allowSelf: false));  // malware as this user
        Assert.False(AgentPipe.IsTrustedOwner(null, SomeUser, allowSelf: false));      // owner unreadable
    }

    [Fact]
    public void A_debug_build_also_takes_its_own_users_pipe_but_never_another_accounts()
    {
        Assert.True(AgentPipe.IsTrustedOwner(SomeUser, SomeUser, allowSelf: true));
        Assert.False(AgentPipe.IsTrustedOwner(OtherUser, SomeUser, allowSelf: true));
        Assert.False(AgentPipe.IsTrustedOwner(SomeUser, null, allowSelf: true));
    }

    [Fact]
    public async Task A_pipe_that_does_not_admit_this_user_is_told_apart_from_one_that_is_not_there()
    {
        var name = "hb-test-denied-" + Guid.NewGuid().ToString("N");
        await Assert.ThrowsAsync<TimeoutException>(() => AgentPipe.ConnectAsync(name, PipeDirection.Out, 100, default));

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(LocalSystem, PipeAccessRights.FullControl, AccessControlType.Allow));
        await using var server = NamedPipeServerStreamAcl.Create(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        await Assert.ThrowsAsync<AgentPipe.DeniedException>(() => AgentPipe.ConnectAsync(name, PipeDirection.Out, 2000, default));
    }

    [Fact]
    public async Task The_owner_read_from_a_connected_client_is_the_servers_token_owner()
    {
        // A pipe this process creates is owned by its token's default owner (the user, or Administrators when elevated).
        var name = "hb-test-owner-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var accepted = server.WaitForConnectionAsync();
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await client.ConnectAsync(5000);
        await accepted;

        Assert.Equal(WindowsIdentity.GetCurrent().Owner, AgentPipe.OwnerOf(client));
    }
}
