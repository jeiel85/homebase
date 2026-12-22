using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LocalOpsBot.Tray.Services;

/// <summary>
/// Hands one secret to the elevated Homebase.Updater.exe (DECISIONS M-111). Its command line, which every program of this
/// user can read, gets only the pipe's name and the secret's SHA-256, and nothing is written to disk. The pipe admits
/// administrators only, and the secret goes to no process but the one just started: this user owns the pipe, so another
/// program of theirs could change who it admits.
/// </summary>
/// <param name="secret">A random secret: its SHA-256 is no secret.</param>
/// <param name="reader">Who may connect; tests, which don't run elevated, pass themselves.</param>
internal sealed class SecretPipe(string secret, SecurityIdentifier? reader = null) : IDisposable
{
    private readonly byte[] _secret = Encoding.ASCII.GetBytes(secret);
    private NamedPipeServerStream? _pipe;

    public string Name { get; } = Guid.NewGuid().ToString("N");
    public string Sha256 => Convert.ToHexString(SHA256.HashData(_secret));

    /// <summary>Creates the pipe; before the updater starts, so nobody else can take the name.</summary>
    public void Open()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(reader ?? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));
        _pipe = NamedPipeServerStreamAcl.Create(Name, PipeDirection.Out, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, inBufferSize: 0, outBufferSize: 512, security);
    }

    /// <summary>Sends the secret to <paramref name="updater"/>; returns once it was sent, or that process is gone.</summary>
    public async Task SendAsync(Process updater)
    {
        var gone = new CancellationTokenSource(); // not disposed: the process can end after this returns
        _ = updater.WaitForExitAsync().ContinueWith(_ => gone.Cancel(), TaskScheduler.Default);
        while (true)
        {
            var pipe = _pipe ?? throw new InvalidOperationException("The pipe is not open.");
            try
            {
                await pipe.WaitForConnectionAsync(gone.Token);
                if (ClientOf(pipe) == updater.Id)
                {
                    // The line fits the pipe's buffer, and the caller keeps the pipe open until the updater is done.
                    await pipe.WriteAsync((byte[])[.. _secret, (byte)'\n'], gone.Token);
                    return;
                }
                TrayLog.Warn("pipe", "Another program connected to the pipe meant for the updater; it got nothing.");
            }
            catch (OperationCanceledException) { return; } // its exit code tells the caller
            catch (Exception ex) when (ex is IOException or Win32Exception) { /* that client is gone again */ }
            pipe.Dispose();
            await Task.Delay(50);
            Open(); // the updater keeps trying to connect
        }
    }

    private static int ClientOf(NamedPipeServerStream pipe) =>
        GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) ? (int)id : throw new Win32Exception();

    public void Dispose()
    {
        _pipe?.Dispose();
        CryptographicOperations.ZeroMemory(_secret);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
