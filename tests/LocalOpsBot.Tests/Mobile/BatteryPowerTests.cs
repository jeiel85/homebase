using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Infrastructure.Mobile;
using Xunit;
using Driver = LocalOpsBot.Infrastructure.Mobile.WindowsBattery.DriverStatus;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>Battery watts (DECISIONS M-97): a laptop's reading from Windows and the presence field's range.</summary>
public class BatteryPowerTests
{
    private const byte Ac = 1, OnBattery = 0, Charging = 8, NoBattery = 128, Unknown = 255;

    [Fact]
    public void A_charging_laptop_reports_watts_in_and_a_running_one_watts_out()
    {
        Assert.Equal(new BatteryReading(64, true, 45.2),
            WindowsBattery.From(Ac, Charging, 64, [new Driver(true, true, false, 45_210, 0)]));
        Assert.Equal(new BatteryReading(71, false, -12.3),
            WindowsBattery.From(OnBattery, 0, 71, [new Driver(false, false, true, 0, 12_300)]));
    }

    [Fact]
    public void A_failing_battery_query_never_throws_to_the_live_view_or_presence()
    {
        // #172: an exception other than WMI's own (here a bad cast) used to escape and stop the live view's device loop.
        var laptop = new WindowsBattery.SystemPowerStatus { ACLineStatus = Ac, BatteryFlag = Charging, BatteryLifePercent = 64 };
        Assert.Equal(new BatteryReading(64, true, null),
            WindowsBattery.Read(() => laptop, () => throw new InvalidCastException("ChargeRate is not a uint")));
        Assert.Null(WindowsBattery.Read(() => throw new DllNotFoundException("kernel32"), () => []));
        Assert.Null(WindowsBattery.Read(() => null, () => throw new InvalidOperationException("never asked")));
    }

    [Fact]
    public void A_ups_on_a_desktop_is_not_a_battery()
    {
        // #172: Windows reports a USB UPS as the system battery, full and on AC.
        var ups = new WindowsBattery.SystemPowerStatus { ACLineStatus = Ac, BatteryFlag = 1, BatteryLifePercent = 100 };
        Assert.Null(WindowsBattery.Read(() => ups, () => throw new InvalidOperationException("never asked"), () => true));
        Assert.Equal(new BatteryReading(100, true, null), WindowsBattery.Read(() => ups, () => [], () => false));
    }

    [Fact]
    public void Windows_power_capabilities_are_read_at_the_right_offsets()
    {
        var caps = new byte[WindowsBattery.PowerCapabilitiesSize];
        Assert.True(WindowsBattery.GetPwrCapabilities(caps));
        // BOOLEANs, both: a wrong layout would land on something else.
        Assert.InRange(caps[WindowsBattery.SystemBatteriesPresentOffset], (byte)0, (byte)1);
        Assert.InRange(caps[WindowsBattery.BatteriesAreShortTermOffset], (byte)0, (byte)1);
    }

    [Fact]
    public void A_full_battery_on_its_charger_reads_zero_and_no_driver_row_leaves_the_watts_unknown()
    {
        Assert.Equal(new BatteryReading(100, true, 0), WindowsBattery.From(Ac, 0, 100, [new Driver(true, false, false, 0, 0)]));
        Assert.Equal(new BatteryReading(100, true, null), WindowsBattery.From(Ac, 0, 100, []));
    }

    [Fact]
    public void Two_batteries_add_up_and_an_unknown_percent_or_ac_state_is_worked_out()
    {
        var r = WindowsBattery.From(Unknown, Charging, Unknown,
            [new Driver(true, true, false, 20_000, 0), new Driver(true, true, false, 10_000, 0)]);
        Assert.Equal(new BatteryReading(null, true, 30), r);
    }

    [Fact]
    public void A_desktop_has_no_battery_reading()
    {
        Assert.Null(WindowsBattery.From(Ac, NoBattery, Unknown, []));
        Assert.Null(WindowsBattery.From(Ac, Unknown, Unknown, []));
    }

    [Fact]
    public void This_pcs_status_carries_its_battery_from_the_first_read()
    {
        // On a laptop the very first Read() must already hold the battery (a desktop has none either way).
        var battery = WindowsBattery.Read();
        var s = new SystemStatusProbe().Read();
        Assert.Equal(battery?.Pct, s.Battery);
        Assert.Equal(battery?.Plugged, s.Charging);
    }

    [Theory]
    [InlineData(18.44, 18.4)]
    [InlineData(-9.96, -10.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(300.0, 300.0)]
    [InlineData(301.0, null)]
    [InlineData(-1_000.0, null)]
    public void Presence_keeps_watts_in_range_to_one_decimal(double sent, double? kept) =>
        Assert.Equal(kept, new PresenceReport(1, DeviceKind.Phone, BatteryW: sent).Sanitized().ToStatus().BatteryW);
}
