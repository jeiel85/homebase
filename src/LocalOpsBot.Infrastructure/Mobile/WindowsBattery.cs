using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Infrastructure.Mobile;

/// <summary>
/// A laptop's battery (DECISIONS M-97): charge and AC power from <c>GetSystemPowerStatus</c>, and the
/// watts going in or out from the battery driver's <c>BatteryStatus</c> (<c>root\WMI</c>, milliwatts).
/// A UPS on a desktop, which Windows also calls a system battery, is not one here (#172).
/// A PC without a battery stops at the first call and never queries WMI; the query gives up after
/// <see cref="QueryTimeout"/> so a busy WMI service never holds a caller.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsBattery
{
    private const byte NoSystemBattery = 128;
    private const byte UnknownStatus = 255;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The battery now, or null on a PC without one (or when Windows does not say). Never throws: the callers are the
    /// live view's device loop and the presence report, and a battery that can't be read must not stop either (#172).
    /// </summary>
    public static BatteryReading? Read() => Read(() => GetSystemPowerStatus(out var ps) ? ps : null, ReadDrivers, IsUps);

    /// <summary>The same with the two sources passed in, for tests.</summary>
    internal static BatteryReading? Read(Func<SystemPowerStatus?> power, Func<IReadOnlyList<DriverStatus>> readDrivers, Func<bool>? isUps = null)
    {
        SystemPowerStatus ps;
        try
        {
            if (power() is not { } status) return null;
            ps = status;
            if (HasBattery(ps.BatteryFlag) && isUps?.Invoke() == true) return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
        IReadOnlyList<DriverStatus> drivers = [];
        if (HasBattery(ps.BatteryFlag))
        {
            // WMI fails in many ways (a missing provider, a stopped service, a timeout, an odd property type):
            // any of them only leaves the watts unknown.
            try { drivers = readDrivers(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        return From(ps.ACLineStatus, ps.BatteryFlag, ps.BatteryLifePercent, drivers);
    }

    /// <summary>One battery as its driver reports it: rates in milliwatts.</summary>
    internal readonly record struct DriverStatus(bool PowerOnline, bool Charging, bool Discharging, uint ChargeRateMw, uint DischargeRateMw);

    internal static bool HasBattery(byte flag) => flag != UnknownStatus && (flag & NoSystemBattery) == 0;

    /// <summary>
    /// The reading from the raw values. Watts are summed over the batteries: charging ones add, discharging
    /// ones subtract, and an idle one (plugged in and full) adds 0. No driver row: the watts stay unknown.
    /// </summary>
    internal static BatteryReading? From(byte acLine, byte flag, byte pct, IReadOnlyList<DriverStatus> drivers)
    {
        if (!HasBattery(flag)) return null;
        double? watts = null;
        foreach (var d in drivers)
        {
            var w = d.Charging ? d.ChargeRateMw / 1000.0 : d.Discharging ? -(d.DischargeRateMw / 1000.0) : 0;
            watts = (watts ?? 0) + w;
        }
        if (watts is { } x) watts = Math.Abs(x) <= PresenceReport.MaxBatteryW ? Math.Round(x, 1) : null;
        var plugged = acLine == 1 || (acLine == UnknownStatus && drivers.Any(d => d.PowerOnline));
        return new BatteryReading(pct <= 100 ? pct : null, plugged, watts);
    }

    /// <summary>
    /// Whether the system battery is a UPS: Windows marks those as short-term
    /// (<c>SYSTEM_POWER_CAPABILITIES.BatteriesAreShortTerm</c>). Unknown reads as a real battery.
    /// </summary>
    private static bool IsUps()
    {
        try
        {
            var caps = new byte[PowerCapabilitiesSize];
            return GetPwrCapabilities(caps) && caps[BatteriesAreShortTermOffset] != 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // SYSTEM_POWER_CAPABILITIES (winnt.h), 76 bytes: single-byte fields up to SystemBatteriesPresent (30) and
    // BatteriesAreShortTerm (31), then 11 four-byte ones.
    internal const int PowerCapabilitiesSize = 76, SystemBatteriesPresentOffset = 30, BatteriesAreShortTermOffset = 31;

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool GetPwrCapabilities([Out] byte[] capabilities);

    private static IReadOnlyList<DriverStatus> ReadDrivers()
    {
        var list = new List<DriverStatus>();
        using var searcher = new ManagementObjectSearcher(@"root\WMI",
            "SELECT PowerOnline, Charging, Discharging, ChargeRate, DischargeRate FROM BatteryStatus",
            new System.Management.EnumerationOptions { Timeout = QueryTimeout, ReturnImmediately = true, Rewindable = false });
        using var results = searcher.Get();
        foreach (ManagementObject o in results)
        {
            using (o)
            {
                list.Add(new DriverStatus(
                    o["PowerOnline"] is true, o["Charging"] is true, o["Discharging"] is true,
                    Rate(o["ChargeRate"]), Rate(o["DischargeRate"])));
            }
        }
        return list;
    }

    // BatteryStatus rates are uint32 milliwatts; 0x80000000 ("unknown") and other nonsense read as 0.
    private static uint Rate(object? v) => v is uint r && r < 0x80000000 ? r : 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
