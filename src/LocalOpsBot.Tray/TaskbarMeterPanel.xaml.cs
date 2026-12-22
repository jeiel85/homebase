using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LocalOpsBot.Infrastructure.Windows;
using LocalOpsBot.Tray.TaskbarMeter;
using Gdi = System.Drawing;

namespace LocalOpsBot.Tray;

/// <summary>
/// Settings › Taskbar (DECISIONS M-83): turn the PC status meter on, where it sits, what it shows and how it looks, with
/// a preview drawn by the meter's own painter. Every click applies at once (per-user settings, no administrator).
/// The meter's right-click menu changes the same settings, so this page follows <see cref="MeterPrefs.Changed"/>.
/// </summary>
public partial class TaskbarMeterPanel : UserControl
{
    // Made-up values for the preview; the disk is busy so "90% and more in orange" shows what it does.
    private static readonly SystemMeterReading Sample = new(
        CpuPct: 12, MemUsedBytes: 8_375_000_000, MemTotalBytes: 17_179_869_184, DiskActivePct: 93, DiskBusiest: "C:",
        GpuPct: 7, NetUpBps: 87_040, NetDownBps: 1_258_291);

    private bool _syncing;

    public TaskbarMeterPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            MeterPrefs.Changed += OnChanged;
            TaskbarMeterHost.StateChanged += OnChanged;
            Sync();
        };
        Unloaded += (_, _) =>
        {
            MeterPrefs.Changed -= OnChanged;
            TaskbarMeterHost.StateChanged -= OnChanged;
        };
    }

    // Moved to a screen of another scale: the preview is drawn in that screen's pixels.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Sync();
    }

    // Both can come from the meter's thread: never wait on it.
    private void OnChanged() => Dispatcher.BeginInvoke(Sync);

    private void Sync()
    {
        _syncing = true;
        try
        {
            var s = MeterPrefs.Current;
            EnabledBox.IsChecked = s.Enabled;
            PlaceTaskbar.IsChecked = s.Placement == MeterPlacement.Taskbar;
            PlaceClock.IsChecked = s.Placement == MeterPlacement.AboveClock;
            PlaceDesktop.IsChecked = s.Placement == MeterPlacement.Desktop;
            CpuBox.IsChecked = s.Cpu;
            MemoryBox.IsChecked = s.Memory;
            DiskBox.IsChecked = s.Disk;
            GpuBox.IsChecked = s.Gpu;
            NetworkBox.IsChecked = s.Network;
            ShapeTwo.IsChecked = s.Shape == MeterShape.TwoLines;
            ShapeOne.IsChecked = s.Shape == MeterShape.OneLine;
            ShapeBars.IsChecked = s.Shape == MeterShape.Bars;
            HighlightBox.IsChecked = s.Highlight;
            NoItemsText.Visibility = s.ShowsAnything ? Visibility.Collapsed : Visibility.Visible;
            var onDesktop = s.Placement == MeterPlacement.Desktop;
            ResetButton.IsEnabled = onDesktop ? s.DesktopMoved : s.Offset != 0 && s.Placement == MeterPlacement.Taskbar;
            MoveButton.Visibility = onDesktop ? Visibility.Visible : Visibility.Collapsed;
            MoveButton.IsEnabled = s.Shown;
            HintText.Text = onDesktop ? L.TmMoveHint : L.TmHint;
            StateText.Text = StateLine(s, TaskbarMeterHost.State);
            RenderPreview(s);
        }
        finally { _syncing = false; }
    }

    internal static string StateLine(MeterSettings s, MeterState state)
    {
        if (!s.Enabled) return L.TmStateOff;
        if (!s.ShowsAnything) return L.TmNoItems;
        return state switch
        {
            { Mode: MeterMode.Taskbar } => L.TmStateTaskbar,
            { Mode: MeterMode.Desktop } => L.TmStateDesktop,
            { Mode: MeterMode.AboveClock, Fallback: MeterFallback.NoDesktop } => L.TmStateFallback(L.TmWhyNoDesktop),
            { Mode: MeterMode.AboveClock, Fallback: MeterFallback.NoTaskbar } => L.TmStateFallback(L.TmWhyNoTaskbar),
            { Mode: MeterMode.AboveClock, Fallback: MeterFallback.Vertical } => L.TmStateFallback(L.TmWhyVertical),
            { Mode: MeterMode.AboveClock, Fallback: MeterFallback.AttachFailed } => L.TmStateFallback(L.TmWhyAttachFailed),
            { Mode: MeterMode.AboveClock, Fallback: MeterFallback.NoRoom } => L.TmStateFallback(L.TmWhyNoRoom),
            { Mode: MeterMode.AboveClock } => L.TmStateClock,
            _ => L.TmStateStarting,
        };
    }

    private void RenderPreview(MeterSettings s)
    {
        var light = TaskbarProbe.LightTaskbar();
        var theme = light ? MeterTheme.Light : MeterTheme.Dark;
        var b = theme.Backdrop;
        PreviewBox.Background = new SolidColorBrush(Color.FromRgb(b.R, b.G, b.B));
        var shown = s with { Enabled = true };
        if (!shown.ShowsAnything)
        {
            PreviewImage.Source = null;
            return;
        }

        var scale = (float)VisualTreeHelper.GetDpi(this).DpiScaleX;
        using var painter = new MeterPainter(scale);
        var size = painter.Measure(shown);
        var width = (int)Math.Ceiling(size.Width);
        var height = (int)Math.Round(48 * scale); // a Windows 11 taskbar
        using var bitmap = MeterPainter.NewBitmap(width, height);
        using (var g = MeterPainter.Prepare(bitmap))
            painter.Draw(g, shown, Sample, 0, 0, height, theme);
        PreviewImage.Source = ToSource(bitmap, 96 * scale);
    }

    private static BitmapSource ToSource(Gdi.Bitmap bitmap, double dpi)
    {
        var rect = new Gdi.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            // At the screen's own DPI the image is shown pixel for pixel, as sharp as on the taskbar.
            var source = BitmapSource.Create(bitmap.Width, bitmap.Height, dpi, dpi, PixelFormats.Pbgra32, null,
                data.Scan0, data.Stride * bitmap.Height, data.Stride);
            source.Freeze();
            return source;
        }
        finally { bitmap.UnlockBits(data); }
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var on = EnabledBox.IsChecked == true;
        MeterPrefs.Update(s => s with { Enabled = on });
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var placement = PlaceClock.IsChecked == true ? MeterPlacement.AboveClock
            : PlaceDesktop.IsChecked == true ? MeterPlacement.Desktop : MeterPlacement.Taskbar;
        var shape = ShapeOne.IsChecked == true ? MeterShape.OneLine : ShapeBars.IsChecked == true ? MeterShape.Bars : MeterShape.TwoLines;
        bool cpu = CpuBox.IsChecked == true, memory = MemoryBox.IsChecked == true, disk = DiskBox.IsChecked == true,
            gpu = GpuBox.IsChecked == true, network = NetworkBox.IsChecked == true, highlight = HighlightBox.IsChecked == true;
        MeterPrefs.Update(s => s with
        {
            Placement = placement,
            Shape = shape,
            Cpu = cpu,
            Memory = memory,
            Disk = disk,
            Gpu = gpu,
            Network = network,
            Highlight = highlight,
        });
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => MeterPrefs.Update(s => s.Placement == MeterPlacement.Desktop
        ? s with { DesktopScreen = null, DesktopX = 1, DesktopY = 1, DesktopMonitorId = null }
        : s with { Offset = 0 });

    private void Move_Click(object sender, RoutedEventArgs e) => TaskbarMeterHost.BeginMove();
}
