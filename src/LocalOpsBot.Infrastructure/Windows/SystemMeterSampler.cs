using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LocalOpsBot.Infrastructure.Mobile;

namespace LocalOpsBot.Infrastructure.Windows;

/// <summary>What a <see cref="SystemMeterSampler"/> reading should include; the rest is not read at all.</summary>
[Flags]
public enum MeterParts
{
    None = 0,
    Cpu = 1,
    Memory = 2,
    Disk = 4,
    Gpu = 8,
    Network = 16,
    All = Cpu | Memory | Disk | Gpu | Network,
}

/// <summary>
/// One reading of this PC's totals. A rate (CPU, disk, GPU, network) is null on the first reading after
/// that part was asked for (there is nothing to compare with yet) and when Windows can't give it.
/// </summary>
/// <param name="DiskBusiest">The busiest physical disk's drive letters ("C:"), or its number when it has none.</param>
public sealed record SystemMeterReading(
    double? CpuPct,
    long? MemUsedBytes,
    long? MemTotalBytes,
    double? DiskActivePct,
    string? DiskBusiest,
    double? GpuPct,
    long? NetUpBps,
    long? NetDownBps)
{
    public double? MemPct => MemUsedBytes is { } used && MemTotalBytes is > 0 and var total ? 100d * used / total : null;
}

/// <summary>
/// The taskbar meter's reader (DECISIONS M-83): this PC's totals only, cheap enough to read every second
/// for as long as the meter is shown. It never starts the per-process sampler, so "collect only while a
/// phone watches" (M-13) still holds for that.
/// <list type="bullet">
/// <item>CPU: the change in <c>GetSystemTimes</c>; memory: <c>GlobalMemoryStatusEx</c>.</item>
/// <item>Disk: the busiest physical disk's active time (100 − <c>% Idle Time</c>, as Task Manager shows per disk),
/// one PDH query.</item>
/// <item>GPU: <see cref="WindowsGpuReader"/>, the busiest adapter; made only when the GPU is asked for.</item>
/// <item>Network: physical Ethernet and Wi-Fi only (the same rule as the phone's live view,
/// <see cref="WindowsResourceSampler.CountsTowardTotals"/>). Which interfaces count is decided from
/// <c>GetIfTable2</c> every 30 s (about 5 ms); each second reads just those with <c>GetIfEntry2</c>.</item>
/// </list>
/// Not thread-safe: one owner calls <see cref="Read"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemMeterSampler : IDisposable
{
    private static readonly TimeSpan NicsMaxAge = TimeSpan.FromSeconds(30);

    private (long Idle, long Total)? _cpuPrev;

    private IntPtr _diskQuery, _diskCounter;
    private bool _diskPrimed, _diskFailed;

    private WindowsGpuReader? _gpu;
    private bool _gpuFailed;

    private uint[] _nics = [];
    private long _nicsReadAt;               // Stopwatch timestamp; 0 = never
    private (long Rx, long Tx, long At)? _netPrev;
    private IntPtr _row;                    // one MIB_IF_ROW2 for GetIfEntry2, reused

    public SystemMeterReading Read(MeterParts parts)
    {
        double? cpu = parts.HasFlag(MeterParts.Cpu) ? ReadCpu() : ForgetCpu();

        long? used = null, total = null;
        if (parts.HasFlag(MeterParts.Memory))
        {
            var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref mem))
            {
                total = (long)mem.TotalPhys;
                used = (long)(mem.TotalPhys - mem.AvailPhys);
            }
        }

        double? disk = null;
        string? busiest = null;
        if (parts.HasFlag(MeterParts.Disk)) (disk, busiest) = ReadDisk();
        else _diskPrimed = false;

        double? gpu = parts.HasFlag(MeterParts.Gpu) ? ReadGpu() : ForgetGpu();

        long? up = null, down = null;
        if (parts.HasFlag(MeterParts.Network)) (up, down) = ReadNetwork();
        else _netPrev = null;

        return new SystemMeterReading(cpu, used, total, disk, busiest, gpu, up, down);
    }

    // ── CPU ──

    private double? ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var total = kernel + user; // kernel time includes idle time
        double? pct = null;
        if (_cpuPrev is { } p && total > p.Total)
            pct = Math.Clamp(100d * (1 - (double)(idle - p.Idle) / (total - p.Total)), 0, 100);
        _cpuPrev = (idle, total);
        return pct;
    }

    private double? ForgetCpu()
    {
        _cpuPrev = null;
        return null;
    }

    // ── Disk ──

    private (double?, string?) ReadDisk()
    {
        if (_diskFailed) return (null, null);
        if (_diskQuery == IntPtr.Zero)
        {
            // English counter names: the localized ones differ per Windows display language.
            if (PdhOpenQueryW(null, IntPtr.Zero, out _diskQuery) != 0
                || PdhAddEnglishCounterW(_diskQuery, @"\PhysicalDisk(*)\% Idle Time", IntPtr.Zero, out _diskCounter) != 0)
            {
                CloseDisk();
                _diskFailed = true; // performance counters off or broken: no disk value, no retry every second
                return (null, null);
            }
        }
        if (PdhCollectQueryData(_diskQuery) != 0) return (null, null);
        if (!_diskPrimed)
        {
            _diskPrimed = true; // a rate counter's first collection has nothing to compare with
            return (null, null);
        }
        var busiest = Busiest(ReadArray(_diskCounter));
        return busiest is { } b ? (b.ActivePct, b.Name) : (null, null);
    }

    /// <summary>
    /// The disk with the highest active time from <c>\PhysicalDisk(*)\% Idle Time</c> instances, "_Total" left out.
    /// An instance is "0 C:" or "1 D: E:" (letters) or just "2" (none): the letters name it when it has any.
    /// </summary>
    internal static (double ActivePct, string Name)? Busiest(IEnumerable<(string Instance, double IdlePct)> idle)
    {
        (double, string)? best = null;
        foreach (var (instance, idlePct) in idle)
        {
            if (string.Equals(instance, "_Total", StringComparison.OrdinalIgnoreCase)) continue;
            var active = Math.Clamp(100 - idlePct, 0, 100);
            if (best is { } b && b.Item1 >= active) continue;
            var space = instance.IndexOf(' ');
            var name = space > 0 && space < instance.Length - 1 ? instance[(space + 1)..].Trim() : instance.Trim();
            best = (active, name);
        }
        return best;
    }

    private void CloseDisk()
    {
        if (_diskQuery != IntPtr.Zero) PdhCloseQuery(_diskQuery);
        _diskQuery = _diskCounter = IntPtr.Zero;
        _diskPrimed = false;
    }

    // ── GPU ──

    private double? ReadGpu()
    {
        if (_gpuFailed) return null;
        try
        {
            _gpu ??= new WindowsGpuReader();
            double? max = null;
            foreach (var g in _gpu.Sample())
                if (g.LoadPct is { } load && (max is null || load > max)) max = load;
            return max;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            _gpuFailed = true;
            return null;
        }
    }

    private double? ForgetGpu()
    {
        // Its counters cost the most of all the parts; let go of them when the GPU is not shown.
        _gpu?.Dispose();
        _gpu = null;
        return null;
    }

    // ── Network ──

    private (long?, long?) ReadNetwork()
    {
        var now = Stopwatch.GetTimestamp();
        if (_nicsReadAt == 0 || Stopwatch.GetElapsedTime(_nicsReadAt, now) >= NicsMaxAge)
        {
            var nics = CountedInterfaces();
            if (!nics.SequenceEqual(_nics)) _netPrev = null; // another set of adapters: start over
            _nics = nics;
            _nicsReadAt = now;
        }

        if (_row == IntPtr.Zero) _row = Marshal.AllocHGlobal(IfRow2Size);
        long rx = 0, tx = 0;
        foreach (var index in _nics)
        {
            Marshal.Copy(EmptyRow, 0, _row, IfRow2Size); // InterfaceLuid 0, so the index picks the row
            Marshal.WriteInt32(_row, IfRow2Index, (int)index);
            if (GetIfEntry2(_row) != 0) continue; // gone since the list was made; the next list drops it
            rx += Marshal.ReadInt64(_row, IfRow2InOctets);
            tx += Marshal.ReadInt64(_row, IfRow2OutOctets);
        }

        long? up = null, down = null;
        if (_netPrev is { } p)
        {
            var seconds = Stopwatch.GetElapsedTime(p.At, now).TotalSeconds;
            if (seconds > 0)
            {
                // A counter that went back (adapter reset) counts as no traffic for this second.
                down = (long)(Math.Max(0, rx - p.Rx) / seconds);
                up = (long)(Math.Max(0, tx - p.Tx) / seconds);
            }
        }
        _netPrev = (rx, tx, now);
        return (up, down);
    }

    /// <summary>
    /// The interfaces whose bytes count: up, not a filter module's copy of an adapter, physical Ethernet or Wi-Fi
    /// (<see cref="WindowsResourceSampler.CountsTowardTotals"/> with the row's own hardware flag).
    /// </summary>
    private static uint[] CountedInterfaces()
    {
        if (GetIfTable2(out var table) != 0) return [];
        try
        {
            var count = Marshal.ReadInt32(table);
            var list = new List<uint>();
            for (var i = 0; i < count; i++)
            {
                var row = table + IfTable2Rows + i * IfRow2Size;
                var flags = Marshal.ReadByte(row, IfRow2Flags);
                var hardware = (flags & 1) != 0;
                var filter = (flags & 2) != 0;
                if (filter || Marshal.ReadInt32(row, IfRow2OperStatus) != 1 /* IfOperStatusUp */) continue;
                var type = (NetworkInterfaceType)Marshal.ReadInt32(row, IfRow2Type);
                var alias = Marshal.PtrToStringUni(row + IfRow2Alias) ?? "";
                var description = Marshal.PtrToStringUni(row + IfRow2Description) ?? "";
                if (WindowsResourceSampler.CountsTowardTotals(type, alias, description, hardware))
                    list.Add((uint)Marshal.ReadInt32(row, IfRow2Index));
            }
            list.Sort();
            return list.ToArray();
        }
        finally { FreeMibTable(table); }
    }

    public void Dispose()
    {
        CloseDisk();
        ForgetGpu();
        if (_row != IntPtr.Zero) Marshal.FreeHGlobal(_row);
        _row = IntPtr.Zero;
    }

    // MIB_IF_ROW2 (netioapi.h), 64-bit layout; checked against .NET's own NetworkInterface statistics.
    private const int IfTable2Rows = 8;          // MIB_IF_TABLE2: ULONG NumEntries, then the rows 8-aligned
    private const int IfRow2Size = 1352;
    private const int IfRow2Index = 8;
    private const int IfRow2Alias = 28;
    private const int IfRow2Description = 542;
    private const int IfRow2Type = 1128;
    private const int IfRow2Flags = 1152;        // InterfaceAndOperStatusFlags: HardwareInterface, FilterInterface, …
    private const int IfRow2OperStatus = 1156;
    private const int IfRow2InOctets = 1208;
    private const int IfRow2OutOctets = 1280;
    private static readonly byte[] EmptyRow = new byte[IfRow2Size];

    private static List<(string Instance, double Value)> ReadArray(IntPtr counter)
    {
        var list = new List<(string, double)>();
        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, ref count, IntPtr.Zero) != PdhMoreData || size == 0) return list;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, ref count, buf) != 0) return list;
            var stride = Marshal.SizeOf<FmtItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<FmtItem>(buf + i * stride);
                if (item.CStatus is not (0 or 1) || item.Name == IntPtr.Zero) continue;
                list.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhFmtDouble = 0x200, PdhFmtNoCap100 = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)] private struct FmtItem { public IntPtr Name; public uint CStatus; public double Value; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [DllImport("iphlpapi.dll")] private static extern int GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")] private static extern int GetIfEntry2(IntPtr row);
    [DllImport("iphlpapi.dll")] private static extern void FreeMibTable(IntPtr memory);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr buffer);
}
