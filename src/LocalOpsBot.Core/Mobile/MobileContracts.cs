using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalOpsBot.Core.Mobile;

/// <summary>
/// Wire contract between the Agent's mobile API and the Homebase Android app
/// (<c>docs/MOBILE_PROTOCOL.md</c>). Every top-level message carries <see cref="MobileProtocol.Schema"/>.
/// Field names are camelCase on the wire; the Android parser mirrors these records.
/// </summary>
public static class MobileProtocol
{
    /// <summary>Snapshot/message shape version. Bump on any breaking field change.</summary>
    public const int Schema = 1;

    /// <summary>API surface version advertised by <c>/api/v1/info</c>.</summary>
    public const int Protocol = 1;

    public const int DefaultPort = 47820;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>Unauthenticated identity probe — enough for the PC list to show "online" and the version.</summary>
public sealed record PcInfo(
    int Schema,
    int Protocol,
    string PcId,
    string PcName,
    string AgentVersion,
    string Os);

/// <summary>Network path names used in <see cref="MobileEndpoint.Transport"/> (DECISIONS M-15~M-18).</summary>
public static class MobileTransport
{
    /// <summary>Tailnet address or MagicDNS name; plain HTTP (WireGuard encrypts the hop).</summary>
    public const string Tailscale = "tailscale";

    /// <summary>Private LAN address; TLS with a self-signed certificate the app pins by SHA-256.</summary>
    public const string Lan = "lan";

    /// <summary>127.0.0.1 with <c>mobile:bindLoopback</c> — development/emulator (adb reverse) only.</summary>
    public const string Loopback = "loopback";
}

/// <summary>
/// One way to reach this PC. <c>CertSha256</c> (lowercase hex of the DER certificate) is set for
/// <see cref="MobileTransport.Lan"/>: the app accepts that certificate and nothing else.
/// </summary>
public sealed record MobileEndpoint(string Transport, string Host, int Port, bool Tls, string? CertSha256 = null);

/// <summary>
/// Content of the pairing QR code (JSON text). <c>Hb</c> marks it as a Homebase payload.
/// <c>Hosts</c> + <c>Port</c> are the v1 Tailscale-only fields older apps read; <c>Endpoints</c>
/// lists every path (LAN, Tailscale) and is what current apps use.
/// </summary>
public sealed record PairingOffer(
    int Hb,
    string PcId,
    string PcName,
    IReadOnlyList<string> Hosts,
    int Port,
    string Code,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<MobileEndpoint> Endpoints);

/// <summary><c>GET /api/v1/endpoints</c>: the current paths, so a paired phone follows DHCP changes.</summary>
public sealed record EndpointsResponse(int Schema, IReadOnlyList<MobileEndpoint> Endpoints);

/// <summary>
/// <c>Kind</c> (DECISIONS M-27): <c>phone</c> (default, what older apps send by omission) or <c>pc</c>.
/// <c>PcId</c> (M-47): a PC names itself, so pairing it by hand brings it back into the group.
/// </summary>
public sealed record PairRequest(string Code, string DeviceName, string? DeviceModel, string? Kind = null, string? PcId = null);

/// <summary><c>Introduced</c> is <c>true</c> for a pairing by group introduction (M-105), else left out.</summary>
public sealed record PairResponse(int Schema, string DeviceId, string Token, string PcId, string PcName, bool? Introduced = null);

public sealed record ErrorResponse(int Schema, string Error, string Message);

public sealed record SystemTotals(
    double CpuPct,
    long MemUsedBytes,
    long MemTotalBytes,
    long IoBps,
    long NetRxBps,
    long NetTxBps,
    long UptimeSec);

/// <summary>Per-process (or aggregated) resource rates for one sampling interval.</summary>
public sealed record ResourceUsage(double CpuPct, long MemBytes, long IoBps, long? NetRxBps, long? NetTxBps)
{
    public static readonly ResourceUsage Zero = new(0, 0, 0, null, null);
}

public sealed record ProcessEntry(int Pid, int ParentPid, string Name, ResourceUsage Usage);

public sealed record WindowTitle(string Title, bool Foreground);

/// <summary>
/// One app as the user sees it: the process owning one or more top-level windows, with its
/// usage aggregated over itself and its window-less descendants (e.g. Windows Terminal → pwsh → node).
/// </summary>
public sealed record AppEntry(
    int Pid,
    string Process,
    bool Foreground,
    IReadOnlyList<WindowTitle> Windows,
    ResourceUsage Usage,
    IReadOnlyList<ProcessEntry> Children);

public sealed record ClaudeSession(string Title, string? Project, DateTimeOffset LastActivity, AgentInfo? Agent = null)
{
    public const string AppName = "Claude Code";

    /// <summary>The same session as a work-tab entry (DECISIONS M-26, M-44).</summary>
    public WorkItem ToWork() => new(WorkKind.Agent, AppName, Title, Project, LastActivity, Agent: Agent);
}

public sealed record LiveSnapshot(
    int Schema,
    DateTimeOffset Ts,
    string PcName,
    SystemTotals System,
    bool SessionAvailable,
    bool NetPerProcess,
    IReadOnlyList<AppEntry> Apps,
    IReadOnlyList<ProcessEntry> Processes,
    IReadOnlyList<ClaudeSession> ClaudeSessions,
    IReadOnlyList<WorkItem>? Work = null,
    HardwareInfo? Hardware = null);

/// <summary>
/// The hardware panel (DECISIONS M-34): CPU model and temperature, GPUs, fixed drives and internet
/// latency. Absent from PCs older than v0.29.0; each field is null (or the list empty) when this PC
/// cannot read it, never zero. <c>Battery</c> (M-97): a laptop's battery; null on a PC without one.
/// </summary>
public sealed record HardwareInfo(
    string? CpuName,
    double? CpuTempC,
    double? BoardTempC,
    IReadOnlyList<GpuReading> Gpus,
    IReadOnlyList<DiskUsage> Disks,
    PingStats? Ping,
    BatteryReading? Battery = null);

/// <summary>
/// A laptop's battery (DECISIONS M-97). <c>Plugged</c>: on AC power. <c>PowerW</c>: watts into the battery
/// (positive, charging) or out of it (negative, running the PC); null when Windows does not say, 0 when
/// plugged in and full.
/// </summary>
public sealed record BatteryReading(int? Pct, bool Plugged, double? PowerW);

/// <summary>
/// One GPU. The main one (discrete before integrated, then most video memory) comes first.
/// <c>Vendor</c>: <c>nvidia</c> · <c>amd</c> · <c>intel</c> · <c>qualcomm</c> · null. <c>Shared*</c> is the
/// system memory the GPU uses, which is where an integrated GPU mostly lives. <c>PowerPct</c> is board
/// power as a share of its limit (all Windows reports without a vendor tool). <c>Source</c> names where
/// the values came from: <c>windows</c>, <c>nvidia-smi</c>, or both joined with <c>+</c>.
/// </summary>
public sealed record GpuReading(
    string Name,
    string? Vendor,
    bool Integrated,
    double? LoadPct,
    double? TempC,
    double? TempMaxC,
    long? VramUsedBytes,
    long? VramTotalBytes,
    long? SharedUsedBytes,
    long? SharedTotalBytes,
    double? PowerW,
    double? PowerLimitW,
    double? PowerPct,
    double? FanPct,
    double? FanRpm,
    double? ClockMhz,
    double? MemClockMhz,
    string? Source);

/// <summary>A fixed drive: <c>Name</c> is the drive letter (<c>C:</c>).</summary>
public sealed record DiskUsage(string Name, long TotalBytes, long UsedBytes);

/// <summary>
/// ICMP round trips to <c>Host</c> while a phone watches: the last one, the average of the answered ones
/// in the window, and the share of the window that went unanswered. <c>Samples</c> is the window's size so far.
/// </summary>
public sealed record PingStats(string Host, double? LastMs, double? AvgMs, double LossPct, int Samples);
