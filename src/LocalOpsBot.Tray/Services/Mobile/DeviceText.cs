using System.Globalization;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Tray.Services.Mobile;

/// <summary>One-line summaries of device state for the dashboard and the Phone tab (DECISIONS M-27, M-29).</summary>
internal static class DeviceText
{
    public static string Status(DeviceStatus? s, string kind)
    {
        if (s is null) return L.DevNoReport;
        var parts = new List<string>();
        if (kind == DeviceKind.Phone)
        {
            if (s.Battery is { } b) parts.Add(L.DevBattery(b, s.Charging == true));
            if (!string.IsNullOrEmpty(s.Network)) parts.Add(s.Network!);
        }
        else
        {
            if (s.CpuPct is { } cpu) parts.Add($"CPU {cpu.ToString("0", CultureInfo.InvariantCulture)}%");
            if (s.MemUsedBytes is { } used && s.MemTotalBytes is { } total && total > 0)
                parts.Add($"RAM {Gb(used)}/{Gb(total)} GB");
            if (s.UptimeSec is { } up) parts.Add(L.DevUptime(TimeSpan.FromSeconds(up)));
        }
        if (!string.IsNullOrEmpty(s.AppVersion)) parts.Add("v" + s.AppVersion);
        return parts.Count == 0 ? L.DevNoReport : string.Join(" · ", parts);
    }

    public static string Seen(DateTimeOffset? at, bool online)
    {
        if (online) return L.DevOnline;
        if (at is null) return L.DevOffline;
        return L.DevSeen(Ago(DateTimeOffset.UtcNow - at.Value));
    }

    public static string Entry(DeviceEntry d, string? via = null) =>
        $"{Seen(d.LastSeenAt, d.Online)} · {Status(d.Status, d.Kind)}" + (via is null ? "" : $" · {L.DevVia(via)}");

    /// <summary>A linked PC on Settings › Phone, either way it is linked (M-47).</summary>
    public static string Pc(LinkedPc p)
    {
        var state = p.Online ? L.DevOnline
            : p.Rejected ? L.DevHubRejected
            : p.LastSeen is { } at ? L.DevSeen(Ago(DateTimeOffset.UtcNow - at))
            : p.Hub ? L.DevHubConnecting : L.DevOffline;
        return $"{state} · {Status(p.Status, DeviceKind.Pc)}" + (p.Phones > 0 ? $" · {L.DevHubPhones(p.Phones)}" : "");
    }

    private static string Gb(long bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture);

    private static string Ago(TimeSpan t) =>
        t.TotalSeconds < 45 ? L.DevJustNow // as Fmt.Ago and the phone app (#163)
        : t.TotalHours < 1 ? L.DevMinutes(Math.Max(1, (int)t.TotalMinutes))
        : t.TotalDays < 1 ? L.DevHours((int)t.TotalHours)
        : L.DevDays((int)t.TotalDays);
}
