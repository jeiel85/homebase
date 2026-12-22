using System.Globalization;
using LocalOpsBot.Infrastructure.Windows;

namespace LocalOpsBot.Tray.TaskbarMeter;

internal enum MeterItem { Cpu, Memory, Disk, Gpu, Up, Down }

/// <summary>One label and value on the meter. <see cref="Fraction"/> (0–1) fills a bar; null when there is no value yet.</summary>
internal readonly record struct MeterCell(MeterItem Item, string Label, string Value, double? Fraction, bool Hot);

/// <summary>
/// What the meter says, as text: no drawing here, so it is tested on its own. Numbers use the invariant culture (the
/// meter is a few characters wide and reads the same in every language); labels are short English abbreviations.
/// </summary>
internal static class MeterFormat
{
    public const string NoValue = "–";
    public const double HotPct = 90;

    // The widest text each kind of value can take: the meter is as wide as these, so it never jumps as numbers change.
    public static readonly string[] PctTemplates = ["100%"];
    public static readonly string[] RateTemplates = ["1023 B/s", "888 KB/s", "888 MB/s", "888 GB/s"];
    public static readonly string[] ShortRateTemplates = ["1023B", "888K", "888M", "888G"];

    public static string Pct(double? value) =>
        value is { } v ? Math.Round(Math.Clamp(v, 0, 100)).ToString("0", CultureInfo.InvariantCulture) + "%" : NoValue;

    /// <summary>Bytes a second in 1024 steps: "0 B/s", "85 KB/s", "1.2 MB/s"; one decimal below 10.</summary>
    public static string Rate(long? bytesPerSecond) => bytesPerSecond is { } b ? Scaled(b, " B/s", " KB/s", " MB/s", " GB/s") : NoValue;

    /// <summary>The one-line meter's narrower rate: "0B", "85K", "1.2M".</summary>
    public static string ShortRate(long? bytesPerSecond) => bytesPerSecond is { } b ? Scaled(b, "B", "K", "M", "G") : NoValue;

    /// <summary>A memory size for the hover card: "7.8 GB", "512 MB".</summary>
    public static string Size(long bytes)
    {
        var gb = bytes / (1024d * 1024 * 1024);
        return gb >= 1
            ? gb.ToString(gb < 100 ? "0.0" : "0", CultureInfo.InvariantCulture) + " GB"
            : (bytes / (1024d * 1024)).ToString("0", CultureInfo.InvariantCulture) + " MB";
    }

    private static string Scaled(long bytes, string b, string k, string m, string g)
    {
        if (bytes < 1024) return Math.Max(0, bytes).ToString(CultureInfo.InvariantCulture) + b;
        string[] units = [k, m, g];
        var v = bytes / 1024d;
        var i = 0;
        while (v >= 999.5 && i < units.Length - 1) // 999.6 would print as a fourth digit: the next unit up instead
        {
            v /= 1024;
            i++;
        }
        // 9.96 rounds to "10.0" with one decimal: show it as "10" like the rest of the two-digit values.
        var text = v < 9.95 ? v.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        return text + units[i];
    }

    /// <summary>The percentage items shown, in the meter's order: CPU, memory, disk, GPU.</summary>
    public static IReadOnlyList<MeterCell> Percents(MeterSettings s, SystemMeterReading r, bool bars = false)
    {
        var list = new List<MeterCell>(4);
        if (s.Cpu) list.Add(Cell(MeterItem.Cpu, "CPU", r.CpuPct, s.Highlight));
        if (s.Memory) list.Add(Cell(MeterItem.Memory, "RAM", r.MemPct, s.Highlight));
        if (s.Disk) list.Add(Cell(MeterItem.Disk, bars ? "DSK" : "DISK", r.DiskActivePct, s.Highlight));
        if (s.Gpu) list.Add(Cell(MeterItem.Gpu, "GPU", r.GpuPct, s.Highlight));
        return list;
    }

    /// <summary>The network rates, send (↑) then receive (↓); none when the network is not shown.</summary>
    public static IReadOnlyList<MeterCell> Network(MeterSettings s, SystemMeterReading r, bool compact = false)
    {
        if (!s.Network) return [];
        return
        [
            new MeterCell(MeterItem.Up, "↑", compact ? ShortRate(r.NetUpBps) : Rate(r.NetUpBps), null, false),
            new MeterCell(MeterItem.Down, "↓", compact ? ShortRate(r.NetDownBps) : Rate(r.NetDownBps), null, false),
        ];
    }

    private static MeterCell Cell(MeterItem item, string label, double? pct, bool highlight) =>
        new(item, label, Pct(pct), pct is { } p ? Math.Clamp(p / 100, 0, 1) : null, highlight && pct >= HotPct);

    /// <summary>The hover card's lines: everything read, with the detail the meter has no room for.</summary>
    public static IReadOnlyList<(string Label, string Value)> Details(MeterSettings s, SystemMeterReading r)
    {
        var list = new List<(string, string)>(6);
        if (s.Cpu) list.Add(("CPU", Pct(r.CpuPct)));
        if (s.Memory)
            list.Add((L.TmCardMemory, r.MemUsedBytes is { } used && r.MemTotalBytes is { } total
                ? $"{Size(used)} / {Size(total)} · {Pct(r.MemPct)}"
                : NoValue));
        if (s.Disk)
            list.Add((L.TmCardDisk, r.DiskActivePct is { } d ? L.TmCardDiskValue(Pct(d), r.DiskBusiest) : NoValue));
        if (s.Gpu) list.Add(("GPU", Pct(r.GpuPct)));
        if (s.Network)
        {
            list.Add((L.TmCardUp, Rate(r.NetUpBps)));
            list.Add((L.TmCardDown, Rate(r.NetDownBps)));
        }
        return list;
    }
}

/// <summary>Where the meter goes, as plain arithmetic on rectangles (pixels).</summary>
internal static class MeterGeometry
{
    /// <summary>
    /// The meter's left edge inside the taskbar: right next to the notification area (<paramref name="notifyLeft"/>,
    /// relative to the taskbar; 0 when unknown, then <paramref name="fallbackRight"/> from the right end), moved left
    /// by <paramref name="offset"/> but never onto the app buttons (<paramref name="buttonsRight"/>, 0 when unknown) or
    /// past the taskbar's left end. Also gives the largest offset allowed, and whether the meter fits at all.
    /// </summary>
    public static (int X, int MaxOffset, bool Fits) InTaskbar(int taskbarWidth, int notifyLeft, int buttonsRight, int width,
        int offset, int gap, int fallbackRight)
    {
        var anchor = (notifyLeft > 0 ? notifyLeft : taskbarWidth - fallbackRight) - gap;
        var minLeft = buttonsRight > 0 ? buttonsRight + gap : 0;
        var maxOffset = Math.Max(0, anchor - width - minLeft);
        var o = Math.Clamp(offset, 0, maxOffset);
        return (Math.Max(0, anchor - width - o), maxOffset, anchor - width >= minLeft);
    }

    /// <summary>
    /// Where Windows 11's centred app buttons end, relative to the taskbar: the group is centred, so it ends as far from
    /// the right end as Start (its first button) is from the left. 0 when that can't be known: buttons on the left, or
    /// Windows 10's taskbar, whose button area always reaches the notification area whatever is open.
    /// </summary>
    public static int CentredButtonsRight(int taskbarWidth, int startLeft, bool centred) =>
        centred && startLeft > 0 && startLeft < taskbarWidth / 2 ? taskbarWidth - startLeft : 0;

    /// <summary>
    /// Whether a foreground window of class <paramref name="windowClass"/> is a full-screen app on
    /// <paramref name="monitor"/>: it covers the whole monitor, taskbar included (a maximized window stops at the
    /// taskbar). The desktop and the taskbars span every screen but are never that.
    /// </summary>
    public static bool CoversScreen(string windowClass, MeterNative.RECT window, MeterNative.RECT monitor) =>
        windowClass is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        && monitor.Width > 0 && monitor.Height > 0
        && window.Left <= monitor.Left && window.Top <= monitor.Top
        && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;

    /// <summary>
    /// One step of the floating meter's fade: from <paramref name="current"/> toward <paramref name="target"/> by at
    /// most <paramref name="step"/> (opacity 0–255).
    /// </summary>
    public static byte FadeStep(byte current, byte target, int step) =>
        (byte)(current < target ? Math.Min(target, current + step) : Math.Max(target, current - step));

    /// <summary>
    /// How far apart two rectangles are, in pixels: 0 when they touch or overlap, else the straight-line gap between
    /// their nearest edges or corners. A point is a 1×1 rectangle.
    /// </summary>
    public static int Gap(MeterNative.RECT a, MeterNative.RECT b)
    {
        var dx = Math.Max(0, Math.Max(a.Left - b.Right, b.Left - a.Right));
        var dy = Math.Max(0, Math.Max(a.Top - b.Bottom, b.Top - a.Bottom));
        return (int)Math.Round(Math.Sqrt((double)dx * dx + (double)dy * dy));
    }

    /// <summary>
    /// The floating meter's opacity (0–255) for something <paramref name="gap"/> pixels away: gone when it is on the
    /// meter, fully shown from <paramref name="fadeZone"/> away, and fainter the closer it gets in between.
    /// </summary>
    public static byte OpacityAt(int gap, int fadeZone) =>
        gap <= 0 ? (byte)0
        : gap >= fadeZone ? (byte)255
        : (byte)Math.Round(255d * gap / fadeZone);

    /// <summary>
    /// The meter on the desktop, at <paramref name="fx"/>, <paramref name="fy"/> of the room a <paramref name="width"/>
    /// by <paramref name="height"/> meter has in <paramref name="work"/> (keeping <paramref name="margin"/> from its edges):
    /// 0 = left/top, 1 = right/bottom. Anything else (out of range, not a number) is taken as the nearest end, or 1.
    /// </summary>
    public static (int X, int Y) OnDesktop(MeterNative.RECT work, int width, int height, int margin, double fx, double fy)
    {
        var roomX = Math.Max(0, work.Width - 2 * margin - width);
        var roomY = Math.Max(0, work.Height - 2 * margin - height);
        return (work.Left + margin + (int)Math.Round(Fraction(fx) * roomX), work.Top + margin + (int)Math.Round(Fraction(fy) * roomY));
    }

    /// <summary>Where a meter dropped at <paramref name="x"/>, <paramref name="y"/> sits in <paramref name="work"/>, as <see cref="OnDesktop"/> reads it.</summary>
    public static (double Fx, double Fy) DesktopFractions(MeterNative.RECT work, int width, int height, int margin, int x, int y)
    {
        var roomX = Math.Max(0, work.Width - 2 * margin - width);
        var roomY = Math.Max(0, work.Height - 2 * margin - height);
        var fx = roomX == 0 ? 1 : Math.Round(Math.Clamp((x - work.Left - margin) / (double)roomX, 0, 1), 4);
        var fy = roomY == 0 ? 1 : Math.Round(Math.Clamp((y - work.Top - margin) / (double)roomY, 0, 1), 4);
        return (fx, fy);
    }

    private static double Fraction(double f) => double.IsNaN(f) ? 1 : Math.Clamp(f, 0, 1);

    /// <summary>The floating meter: the bottom-right corner of the work area, just above the clock.</summary>
    public static (int X, int Y) AboveClock(int workRight, int workBottom, int width, int height, int margin) =>
        (workRight - width - margin, workBottom - height - margin);

    /// <summary>
    /// The hint beside the lifted desktop meter: centred above it, below it when there is no room above, kept inside
    /// <paramref name="work"/>.
    /// </summary>
    public static (int X, int Y) MoveHint(MeterNative.RECT meter, MeterNative.RECT work, int width, int height, int gap)
    {
        var x = Math.Clamp((meter.Left + meter.Right) / 2 - width / 2, work.Left, Math.Max(work.Left, work.Right - width));
        var above = meter.Top - gap - height;
        return (x, above >= work.Top ? above : meter.Bottom + gap);
    }

    /// <summary>
    /// The hover card: centred over the meter, kept inside the monitor, above the taskbar (below it when the taskbar
    /// is at the top of the screen).
    /// </summary>
    public static (int X, int Y) Card(int meterLeft, int meterRight, int taskbarTop, int taskbarBottom, bool taskbarAtTop,
        int monitorLeft, int monitorRight, int width, int height, int gap)
    {
        var x = (meterLeft + meterRight) / 2 - width / 2;
        x = Math.Clamp(x, monitorLeft + gap, Math.Max(monitorLeft + gap, monitorRight - width - gap));
        var y = taskbarAtTop ? taskbarBottom + gap : taskbarTop - height - gap;
        return (x, y);
    }
}
