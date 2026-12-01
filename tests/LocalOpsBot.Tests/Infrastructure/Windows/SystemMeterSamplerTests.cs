using LocalOpsBot.Infrastructure.Windows;
using Xunit;

namespace LocalOpsBot.Tests.Infrastructure.Windows;

/// <summary>The taskbar meter's reader (DECISIONS M-83): the busiest disk, and real readings of this PC.</summary>
public sealed class SystemMeterSamplerTests
{
    [Fact]
    public void Busiest_disk_is_the_one_with_the_least_idle_time_and_leaves_out_the_total()
    {
        var busiest = SystemMeterSampler.Busiest([("_Total", 10), ("0 C:", 97), ("1 D: E:", 40), ("2", 80)]);

        Assert.NotNull(busiest);
        Assert.Equal(60, busiest!.Value.ActivePct, 3);
        Assert.Equal("D: E:", busiest.Value.Name);
    }

    [Fact]
    public void A_disk_without_letters_goes_by_its_number_and_values_stay_within_0_to_100()
    {
        var busiest = SystemMeterSampler.Busiest([("3", -5)]);

        Assert.Equal(("3", 100d), (busiest!.Value.Name, busiest.Value.ActivePct));
        Assert.Null(SystemMeterSampler.Busiest([("_Total", 50)]));
    }

    [Fact]
    public void Rates_come_from_the_second_reading_on_and_only_the_parts_asked_for_are_read()
    {
        using var sampler = new SystemMeterSampler();

        var first = sampler.Read(MeterParts.Cpu | MeterParts.Memory | MeterParts.Network);
        Assert.Null(first.CpuPct); // nothing to compare with yet
        Assert.Null(first.NetUpBps);
        Assert.True(first.MemTotalBytes > 0);
        Assert.InRange(first.MemPct!.Value, 0, 100);
        Assert.Null(first.DiskActivePct); // not asked for
        Assert.Null(first.GpuPct);

        Thread.Sleep(250);
        var second = sampler.Read(MeterParts.Cpu | MeterParts.Memory | MeterParts.Network);
        Assert.InRange(second.CpuPct!.Value, 0, 100);
        // A machine without a physical adapter (some build agents) has no network rate at all; never a negative one.
        if (second.NetDownBps is { } down) Assert.True(down >= 0);
        if (second.NetUpBps is { } up) Assert.True(up >= 0);

        var memoryOnly = sampler.Read(MeterParts.Memory);
        Assert.Null(memoryOnly.CpuPct);
        Assert.Null(memoryOnly.NetDownBps);
    }

    [Fact]
    public void Disk_activity_reads_from_the_second_collection()
    {
        using var sampler = new SystemMeterSampler();

        Assert.Null(sampler.Read(MeterParts.Disk).DiskActivePct);
        Thread.Sleep(250);
        var second = sampler.Read(MeterParts.Disk);

        // Performance counters can be turned off on a machine; when they work the value is a percentage.
        if (second.DiskActivePct is { } pct) Assert.InRange(pct, 0, 100);
    }
}
