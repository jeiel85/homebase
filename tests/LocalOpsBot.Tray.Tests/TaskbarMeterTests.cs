using System.Globalization;
using System.IO;
using LocalOpsBot.Infrastructure.Windows;
using LocalOpsBot.Tray.TaskbarMeter;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// The taskbar meter (DECISIONS M-83): what it says, where it goes, how its settings are kept, and that its size does
/// not depend on the numbers it shows.
/// </summary>
[Collection("TaskbarMeter")]
public class TaskbarMeterTests : IDisposable
{
    private static readonly SystemMeterReading Reading = new(
        CpuPct: 94.4, MemUsedBytes: 8_375_000_000, MemTotalBytes: 17_179_869_184, DiskActivePct: 3, DiskBusiest: "C:",
        GpuPct: 7, NetUpBps: 87_040, NetDownBps: 1_258_291);

    private readonly string _prefs = Path.Combine(Path.GetTempPath(), "hb-meter-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;

    public TaskbarMeterTests()
    {
        MeterPrefs.Reset();
        MeterPrefs.PathOverride = _prefs;
    }

    public void Dispose()
    {
        MeterPrefs.Reset();
        MeterPrefs.PathOverride = null;
        CultureInfo.CurrentUICulture = _culture;
        File.Delete(_prefs);
    }

    [Theory]
    [InlineData(0L, "0 B/s")]
    [InlineData(1023L, "1023 B/s")]
    [InlineData(1024L, "1.0 KB/s")]
    [InlineData(87_040L, "85 KB/s")]
    [InlineData(1_258_291L, "1.2 MB/s")]
    [InlineData(1_047_552L, "1.0 MB/s")]   // 1023 KB: the next unit up, not a fourth digit
    [InlineData(10_400_000L, "9.9 MB/s")]
    [InlineData(10_485_760L, "10 MB/s")]
    [InlineData(5_000_000_000L, "4.7 GB/s")]
    public void Rates_are_short_and_never_need_more_than_three_digits(long bytes, string expected) =>
        Assert.Equal(expected, MeterFormat.Rate(bytes));

    [Fact]
    public void The_one_line_meter_uses_single_letter_units_and_a_missing_value_is_a_dash()
    {
        Assert.Equal("85K", MeterFormat.ShortRate(87_040));
        Assert.Equal("1.2M", MeterFormat.ShortRate(1_258_291));
        Assert.Equal("512B", MeterFormat.ShortRate(512));
        Assert.Equal(MeterFormat.NoValue, MeterFormat.Rate(null));
        Assert.Equal(MeterFormat.NoValue, MeterFormat.Pct(null));
        Assert.Equal("100%", MeterFormat.Pct(99.6));
        Assert.Equal("12%", MeterFormat.Pct(12.4));
        Assert.Equal("7.8 GB", MeterFormat.Size(8_375_000_000));
        Assert.Equal("512 MB", MeterFormat.Size(512L * 1024 * 1024));
    }

    [Fact]
    public void Only_the_items_turned_on_show_in_order_and_90_percent_is_highlighted_when_asked()
    {
        var s = new MeterSettings(Gpu: true);
        var cells = MeterFormat.Percents(s, Reading);

        Assert.Equal(["CPU", "RAM", "DISK", "GPU"], cells.Select(c => c.Label));
        Assert.True(cells[0].Hot);
        Assert.False(cells[1].Hot);
        Assert.Equal(0.944, cells[0].Fraction!.Value, 3);

        Assert.All(MeterFormat.Percents(s with { Highlight = false }, Reading), c => Assert.False(c.Hot));
        Assert.Equal(["RAM", "DSK"], MeterFormat.Percents(new MeterSettings(Cpu: false), Reading, bars: true).Select(c => c.Label));
        Assert.Empty(MeterFormat.Network(s with { Network = false }, Reading));
        Assert.Equal(["85K", "1.2M"], MeterFormat.Network(s, Reading, compact: true).Select(c => c.Value));
    }

    [Fact]
    public void The_hover_card_spells_out_memory_and_the_busiest_disk()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var lines = MeterFormat.Details(new MeterSettings(), Reading).ToDictionary(l => l.Label, l => l.Value);

        Assert.Equal("7.8 GB / 16.0 GB · 49%", lines["Memory"]);
        Assert.Equal("3% active (busiest: C:)", lines["Disk"]);
        Assert.Equal("85 KB/s", lines["Send"]);
        Assert.False(lines.ContainsKey("GPU")); // off by default
    }

    [Fact]
    public void On_the_taskbar_the_meter_sits_left_of_the_notification_area_and_never_on_the_app_buttons()
    {
        // This PC's taskbar: 1920 wide, the notification area from 1523, a 206-pixel meter.
        Assert.Equal((1313, 1313, true), MeterGeometry.InTaskbar(1920, 1523, 0, 206, 0, gap: 4, fallbackRight: 200));

        // Dragged left by 300; then further than the taskbar allows.
        Assert.Equal(1013, MeterGeometry.InTaskbar(1920, 1523, 0, 206, 300, 4, 200).X);
        Assert.Equal(0, MeterGeometry.InTaskbar(1920, 1523, 0, 206, 5000, 4, 200).X);

        // Centred app buttons reaching 1401: room for a 98-pixel meter, not a 206-pixel one.
        Assert.False(MeterGeometry.InTaskbar(1920, 1523, 1401, 206, 0, 4, 200).Fits);
        var narrow = MeterGeometry.InTaskbar(1920, 1523, 1401, 98, 500, 4, 200);
        Assert.True(narrow.Fits);
        Assert.Equal(1405, narrow.X); // dragged as far as the buttons, no further

        // No notification area found: a fixed distance from the right end.
        Assert.Equal(1920 - 200 - 4 - 206, MeterGeometry.InTaskbar(1920, 0, 0, 206, 0, 4, 200).X);
    }

    [Fact]
    public void On_the_desktop_the_meter_goes_where_it_was_dropped_and_stays_on_screen()
    {
        // A 1920x1032 work area to the right of the primary screen, a 240x50 meter, 16 px from the edges.
        var work = new MeterNative.RECT { Left = 1920, Top = 0, Right = 3840, Bottom = 1032 };

        // The usual spot: bottom right.
        Assert.Equal((3840 - 16 - 240, 1032 - 16 - 50), MeterGeometry.OnDesktop(work, 240, 50, 16, 1, 1));
        Assert.Equal((1920 + 16, 16), MeterGeometry.OnDesktop(work, 240, 50, 16, 0, 0));

        // Dropped somewhere: saved as shares of the room, which give the same spot back.
        var (fx, fy) = MeterGeometry.DesktopFractions(work, 240, 50, 16, 2500, 300);
        Assert.Equal((2500, 300), MeterGeometry.OnDesktop(work, 240, 50, 16, fx, fy));

        // Dropped half off the screen: kept inside.
        Assert.Equal((0d, 1d), MeterGeometry.DesktopFractions(work, 240, 50, 16, 1700, 1100));

        // A smaller screen later (or a bigger scale): the same shares still land inside it.
        var small = new MeterNative.RECT { Left = 0, Top = 0, Right = 1280, Bottom = 680 };
        var (x, y) = MeterGeometry.OnDesktop(small, 240, 50, 16, fx, fy);
        Assert.InRange(x, 16, 1280 - 16 - 240);
        Assert.InRange(y, 16, 680 - 16 - 50);

        // A broken settings file can't push it off screen.
        Assert.Equal((3840 - 16 - 240, 16), MeterGeometry.OnDesktop(work, 240, 50, 16, double.NaN, -3));
    }

    [Fact]
    public void The_desktop_spot_is_saved_and_reset_is_offered_only_once_it_was_moved()
    {
        Assert.False(new MeterSettings().DesktopMoved);
        var moved = new MeterSettings(Placement: MeterPlacement.Desktop, DesktopScreen: @"\\.\DISPLAY2", DesktopX: 0.25, DesktopY: 0.5);
        Assert.True(moved.DesktopMoved);
        Assert.Equal(moved, MeterPrefs.Deserialize(MeterPrefs.Serialize(moved)));
        // Settings saved before this version have no spot: the usual one.
        Assert.False(MeterPrefs.Deserialize("""{ "Enabled": true, "Placement": "Desktop" }""").DesktopMoved);
    }

    [Fact]
    public void A_choice_from_a_newer_version_reads_as_the_default_and_keeps_the_rest()
    {
        // #175: one unknown name used to throw the whole file away, turning the meter off.
        var s = MeterPrefs.Deserialize("""{ "Enabled": true, "Placement": "Hologram", "Shape": "Bars", "Gpu": true, "Offset": 40 }""");
        Assert.Equal(new MeterSettings(Enabled: true, Shape: MeterShape.Bars, Gpu: true, Offset: 40), s);
        Assert.Equal(MeterPlacement.Desktop, MeterPrefs.Deserialize("""{ "Placement": 2 }""").Placement);
        Assert.Equal(MeterPlacement.Taskbar, MeterPrefs.Deserialize("""{ "Placement": 9 }""").Placement);
        Assert.Equal(MeterPlacement.Taskbar, MeterPrefs.Deserialize("""{ "Placement": null }""").Placement);
    }

    [Fact]
    public void The_desktop_meter_follows_its_monitor_not_the_name_it_had()
    {
        const string left = @"\\?\DISPLAY#GSM5B09#4&1&0&UID1#{e6f0}", right = @"\\?\DISPLAY#GSM5B09#4&1&0&UID2#{e6f0}";
        // #177: plugged in again, the two swapped names.
        Assert.Equal(@"\\.\DISPLAY2", TaskbarProbe.PickScreen(left, [(@"\\.\DISPLAY1", right), (@"\\.\DISPLAY2", left.ToUpperInvariant())]));
        // Unplugged: the primary one, not whichever has its old name now.
        Assert.Null(TaskbarProbe.PickScreen(left, [(@"\\.\DISPLAY1", right), (@"\\.\DISPLAY3", null)]));
        // Saved before the id was kept: by name.
        Assert.Equal(@"\\.\DISPLAY2", TaskbarProbe.ResolveScreen(null, @"\\.\DISPLAY2"));
    }

    [Fact]
    public void The_move_hint_sits_above_the_meter_or_below_it_at_the_top()
    {
        var work = new MeterNative.RECT { Left = 1920, Top = 0, Right = 3840, Bottom = 1040 };
        static MeterNative.RECT Meter(int x, int y) => new() { Left = x, Top = y, Right = x + 240, Bottom = y + 50 };
        Assert.Equal((2570, 432), MeterGeometry.MoveHint(Meter(2600, 500), work, 300, 60, 8));
        Assert.Equal((2570, 78), MeterGeometry.MoveHint(Meter(2600, 20), work, 300, 60, 8));
        Assert.Equal((3840 - 300, 432), MeterGeometry.MoveHint(Meter(3700, 500), work, 300, 60, 8));
        Assert.Equal((1920, 432), MeterGeometry.MoveHint(Meter(1900, 500), work, 300, 60, 8));
    }

    [Fact]
    public void Centred_buttons_end_as_far_from_the_right_as_start_is_from_the_left()
    {
        Assert.Equal(1401, MeterGeometry.CentredButtonsRight(1920, 519, centred: true));
        Assert.Equal(0, MeterGeometry.CentredButtonsRight(1920, 519, centred: false));
        Assert.Equal(0, MeterGeometry.CentredButtonsRight(1920, 0, centred: true));
        Assert.Equal(0, MeterGeometry.CentredButtonsRight(1920, 1200, centred: true));
    }

    [Fact]
    public void The_floating_meter_and_the_hover_card_stay_on_screen()
    {
        Assert.Equal((1702, 984), MeterGeometry.AboveClock(1920, 1032, 210, 40, 8));

        // Centred over the meter, above a bottom taskbar…
        Assert.Equal((1349, 891), MeterGeometry.Card(1430, 1520, 1032, 1080, false, 0, 1920, 253, 133, 8));
        // …but not past the screen's edge, and below a top taskbar.
        Assert.Equal((1920 - 253 - 8, 56), MeterGeometry.Card(1800, 1910, 0, 48, true, 0, 1920, 253, 133, 8));
    }

    [Fact]
    public void The_floating_meter_fades_as_the_pointer_or_caret_comes_near()
    {
        var meter = new MeterNative.RECT { Left = 1702, Top = 984, Right = 1912, Bottom = 1024 };
        static MeterNative.RECT Point(int x, int y) => new() { Left = x, Top = y, Right = x + 1, Bottom = y + 1 };

        // On it, touching it, beside it, below it, off a corner.
        Assert.Equal(0, MeterGeometry.Gap(meter, Point(1800, 1000)));
        Assert.Equal(0, MeterGeometry.Gap(meter, Point(1912, 1000)));
        Assert.Equal(20, MeterGeometry.Gap(meter, Point(1681, 1000)));
        Assert.Equal(26, MeterGeometry.Gap(meter, Point(1800, 1050)));
        Assert.Equal(5, MeterGeometry.Gap(meter, Point(1698, 1028)));    // 3 across, 4 down
        // A caret is a thin rectangle: one reaching into the meter is on it.
        Assert.Equal(0, MeterGeometry.Gap(meter, new MeterNative.RECT { Left = 1690, Top = 990, Right = 1710, Bottom = 1008 }));

        // Gone on it, fainter the closer it gets, fully shown from the edge of the zone.
        Assert.Equal(0, MeterGeometry.OpacityAt(0, 48));
        Assert.Equal(64, MeterGeometry.OpacityAt(12, 48));
        Assert.Equal(128, MeterGeometry.OpacityAt(24, 48));
        Assert.Equal(255, MeterGeometry.OpacityAt(48, 48));
        Assert.Equal(255, MeterGeometry.OpacityAt(300, 48));

        // There and back in steps, never past the target.
        Assert.Equal(195, MeterGeometry.FadeStep(255, 0, 60));
        Assert.Equal(0, MeterGeometry.FadeStep(35, 0, 60));
        Assert.Equal(60, MeterGeometry.FadeStep(0, 255, 60));
        Assert.Equal(255, MeterGeometry.FadeStep(220, 255, 60));
        Assert.Equal(128, MeterGeometry.FadeStep(128, 128, 60));
    }

    [Fact]
    public void Settings_are_kept_per_user_with_readable_names_and_a_broken_file_means_defaults()
    {
        MeterPrefs.Update(s => s with { Enabled = true, Shape = MeterShape.Bars, Gpu = true, Offset = 120 });

        var text = File.ReadAllText(_prefs);
        Assert.Contains("\"Bars\"", text);
        MeterPrefs.Reset();
        MeterPrefs.PathOverride = _prefs;
        Assert.Equal(new MeterSettings(Enabled: true, Shape: MeterShape.Bars, Gpu: true, Offset: 120), MeterPrefs.Current);

        Assert.Equal(new MeterSettings(), MeterPrefs.Deserialize("{ not json"));
        var desktop = new MeterSettings(Enabled: true, Placement: MeterPlacement.Desktop);
        Assert.Contains("\"Desktop\"", MeterPrefs.Serialize(desktop));
        Assert.Equal(desktop, MeterPrefs.Deserialize(MeterPrefs.Serialize(desktop)));
        Assert.False(new MeterSettings(Enabled: true, Cpu: false, Memory: false, Disk: false, Network: false).Shown);
    }

    [Fact]
    public void A_change_is_announced_once_and_no_change_is_not()
    {
        var count = 0;
        void Count() => count++;
        MeterPrefs.Changed += Count;
        try
        {
            MeterPrefs.Update(s => s with { Enabled = true });
            MeterPrefs.Update(s => s with { Enabled = true });
            Assert.Equal(1, count);
        }
        finally { MeterPrefs.Changed -= Count; }
    }

    [Fact]
    public void Preview_settings_never_touch_the_file()
    {
        MeterPrefs.UseMemoryOnly(new MeterSettings(Enabled: true));
        MeterPrefs.Update(s => s with { Offset = 40 });

        Assert.False(File.Exists(_prefs));
        Assert.Equal(40, MeterPrefs.Current.Offset);
    }

    [Theory]
    [InlineData("TwoLines")]
    [InlineData("OneLine")]
    [InlineData("Bars")]
    public void Every_look_fits_a_windows_11_taskbar(string shape)
    {
        using var painter = new MeterPainter(1);
        var size = painter.Measure(new MeterSettings(Shape: Enum.Parse<MeterShape>(shape), Gpu: true));

        Assert.InRange(size.Height, 1, 48 - 8);
        Assert.InRange(size.Width, 40, 420);
    }

    [Fact]
    public void Two_lines_are_narrower_than_one_and_a_row_goes_when_its_items_are_off()
    {
        using var painter = new MeterPainter(1);
        var two = painter.Measure(new MeterSettings());
        var one = painter.Measure(new MeterSettings(Shape: MeterShape.OneLine));
        var netOnly = painter.Measure(new MeterSettings(Cpu: false, Memory: false, Disk: false));

        Assert.True(two.Width < one.Width);
        Assert.Equal(2 * painter.LineHeight, two.Height);
        Assert.Equal(painter.LineHeight, netOnly.Height);
    }

    // Windows' "busy" counts only when the foreground window covers the screen the floating meter is on: a Remote
    // Desktop session reports busy with no full-screen window at all.
    [Theory]
    [InlineData("Chrome_WidgetWin_1", 0, 0, 1920, 1080, true)]         // a full-screen video, F11
    [InlineData("UnityWndClass", -1, -1, 1921, 1081, true)]             // a borderless game a pixel larger
    [InlineData("Chrome_WidgetWin_1", -8, -8, 1928, 1040, false)]      // maximized: stops at the taskbar
    [InlineData("Notepad", 200, 100, 900, 700, false)]                  // an ordinary window
    [InlineData("Chrome_WidgetWin_1", 1920, 0, 3840, 1080, false)]     // full screen on the other monitor
    [InlineData("Progman", -1920, 0, 3840, 1080, false)]                // the desktop spans every screen
    [InlineData("WorkerW", 0, 0, 1920, 1080, false)]
    [InlineData("Shell_TrayWnd", 0, 0, 1920, 1080, false)]
    public void Only_a_window_covering_the_meters_screen_counts_as_full_screen(
        string windowClass, int left, int top, int right, int bottom, bool covers)
    {
        var monitor = new MeterNative.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var window = new MeterNative.RECT { Left = left, Top = top, Right = right, Bottom = bottom };
        Assert.Equal(covers, MeterGeometry.CoversScreen(windowClass, window, monitor));
    }

    [Fact]
    public void A_larger_scale_draws_larger()
    {
        using var small = new MeterPainter(1);
        using var large = new MeterPainter(1.5f);

        Assert.InRange(large.Measure(new MeterSettings()).Width / small.Measure(new MeterSettings()).Width, 1.35, 1.65);
    }

    [Fact]
    public void The_settings_page_says_why_a_taskbar_meter_floats()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var on = new MeterSettings(Enabled: true);

        Assert.Equal("Off", TaskbarMeterPanel.StateLine(new MeterSettings(), new MeterState(MeterMode.Off)));
        Assert.Equal("Shown on the taskbar", TaskbarMeterPanel.StateLine(on, new MeterState(MeterMode.Taskbar)));
        Assert.Contains("no free space", TaskbarMeterPanel.StateLine(on, new MeterState(MeterMode.AboveClock, MeterFallback.NoRoom)));
        Assert.Contains("side of the screen", TaskbarMeterPanel.StateLine(on, new MeterState(MeterMode.AboveClock, MeterFallback.Vertical)));
        Assert.Equal("Shown on the desktop", TaskbarMeterPanel.StateLine(on, new MeterState(MeterMode.Desktop)));
        Assert.Contains("wallpaper window", TaskbarMeterPanel.StateLine(on, new MeterState(MeterMode.AboveClock, MeterFallback.NoDesktop)));
        Assert.Equal("Pick at least one item to show.",
            TaskbarMeterPanel.StateLine(on with { Cpu = false, Memory = false, Disk = false, Network = false }, default));
    }
}
