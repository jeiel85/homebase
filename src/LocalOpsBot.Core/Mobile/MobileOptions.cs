namespace LocalOpsBot.Core.Mobile;

/// <summary>Config section <c>mobile</c>. Off by default — the Tray's Settings › Phone tab turns it on.</summary>
public sealed class MobileOptions
{
    public const string SectionName = "mobile";

    public bool Enabled { get; set; }

    public int Port { get; set; } = MobileProtocol.DefaultPort;

    /// <summary>Listen on this PC's Tailscale address(es) (plain HTTP inside the tailnet).</summary>
    public bool Tailscale { get; set; } = true;

    /// <summary>
    /// Also listen on private LAN addresses (10/8, 172.16/12, 192.168/16) of adapters with a default
    /// gateway, over TLS with a pinned self-signed certificate. Firewall: LocalSubnet, Private profile.
    /// </summary>
    public bool Lan { get; set; }

    /// <summary>Also listen on 127.0.0.1 (development / emulator only).</summary>
    public bool BindLoopback { get; set; }

    /// <summary>Live push interval while a phone is watching. Clamped to 500..10000 ms.</summary>
    public int LiveIntervalMs { get; set; } = 1000;

    /// <summary>Let the Tray report active Claude Code session titles (title/project/time only).</summary>
    public bool ClaudeSessions { get; set; } = true;

    /// <summary>
    /// Host the live view pings every 2 s for internet latency and loss (DECISIONS M-34), only while a
    /// phone is watching. Empty turns pinging off.
    /// </summary>
    public string? PingHost { get; set; } = "1.1.1.1";

    /// <summary>
    /// Run <c>nvidia-smi</c> while a phone is watching, for an NVIDIA card's power, clocks and fan
    /// (DECISIONS M-34). Off keeps a laptop's discrete GPU free to power down; the card then shows
    /// what Windows reports only.
    /// </summary>
    public bool NvidiaSmi { get; set; } = true;

    /// <summary>
    /// SID of the Windows user whose Tray may use the Agent's pipes, the notification pipe included (written by setup on
    /// a new install, and by the Tray when it turns on the phone connection or notification forwarding).
    /// Empty → the PC's administrator accounts (M-107).
    /// </summary>
    public string? UserSid { get; set; }

    /// <summary>
    /// How much the PC keeps at once for files on the way (DECISIONS M-66), in GiB, for each direction: files coming in
    /// before the Tray saves them, files going out until every device has them. 1–1024; 10 by default.
    /// </summary>
    public int FilesStoreGiB { get; set; } = 10;

    /// <summary>What phones may ask this PC to do (DECISIONS M-69). Lock, screen off and media are on; restart and sleep are not.</summary>
    public CommandOptions Commands { get; set; } = new();

    public int ClampedIntervalMs => Math.Clamp(LiveIntervalMs, 500, 10_000);

    public long FilesStoreBytes => Math.Clamp(FilesStoreGiB, 1, 1024) * 1024L * 1024 * 1024;
}

/// <summary>
/// <c>mobile.commands</c> (DECISIONS M-69): the remote commands phones may ask for. Custom ones are registered in the Tray by
/// the signed-in user and need nothing here. <see cref="Wake"/>: tell phones this PC's MAC addresses (Wake-on-LAN).
/// </summary>
public sealed class CommandOptions
{
    public bool Lock { get; set; } = true;
    public bool ScreenOff { get; set; } = true;
    public bool Media { get; set; } = true;
    public bool Restart { get; set; }
    public bool Sleep { get; set; }
    public bool Wake { get; set; } = true;
}
