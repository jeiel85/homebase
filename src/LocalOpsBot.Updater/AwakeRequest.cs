using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LocalOpsBot.Updater;

/// <summary>
/// A power request: until disposed, Windows doesn't go to sleep on its own, and keeps this process running if the screen
/// goes off on a PC with Modern Standby. Closing the lid or choosing Sleep still works, and on battery Windows ends the
/// request after a few minutes, so nothing may rely on it.
/// </summary>
internal sealed class AwakeRequest : IDisposable
{
    private const uint SimpleString = 1; // POWER_REQUEST_CONTEXT_SIMPLE_STRING
    private const int SystemRequired = 1, ExecutionRequired = 3; // POWER_REQUEST_TYPE

    private readonly SafeFileHandle _request;

    /// <summary>Why Windows refused, or null.</summary>
    public string? Error { get; }

    public AwakeRequest()
    {
        var reason = Marshal.StringToHGlobalUni("Installing a Homebase update");
        try
        {
            _request = PowerCreateRequest(new ReasonContext { Flags = SimpleString, Reason = reason });
        }
        finally
        {
            Marshal.FreeHGlobal(reason); // Windows keeps its own copy
        }
        if (_request.IsInvalid || !PowerSetRequest(_request, SystemRequired) || !PowerSetRequest(_request, ExecutionRequired))
            Error = new Win32Exception(Marshal.GetLastPInvokeError()).Message;
    }

    /// <summary>Closing the handle ends the requests made with it.</summary>
    public void Dispose() => _request.Dispose();

    /// <summary>REASON_CONTEXT. The reason is a union; the unused fields make up the size of its larger member.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public nint Reason;
        private readonly nint _unused1;
        private readonly nint _unused2;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle PowerCreateRequest(in ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(SafeFileHandle request, int type);
}
