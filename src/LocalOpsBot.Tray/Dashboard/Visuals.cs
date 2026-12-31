using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LocalOpsBot.Tray.Dashboard;

/// <summary>
/// The device page's palette: the phone app's roles by day (mobile ui/Theme.kt, guide/DESIGN.md) — a pale field,
/// white plates and an always-dark wall whose lit windows are the load — so the PC and the phone read as one product.
/// </summary>
internal static class Hb
{
    public static readonly Brush Field = B(0xE9, 0xF0, 0xEF);
    public static readonly Brush Plate = B(0xFF, 0xFF, 0xFF);
    public static readonly Brush PlateHover = B(0xF2, 0xF7, 0xF6);
    public static readonly Brush Hairline = B(0xD3, 0xDF, 0xDD);
    public static readonly Brush Ink = B(0x0E, 0x2B, 0x2C);
    public static readonly Brush InkSoft = B(0x45, 0x60, 0x5D);
    public static readonly Brush Slab = B(0x0F, 0x33, 0x38);
    public static readonly Brush SlabRaised = B(0x17, 0x43, 0x4A);
    public static readonly Brush OnSlab = B(0xEA, 0xF3, 0xF1);
    public static readonly Brush OnSlabSoft = B(0xA3, 0xBF, 0xBB);
    public static readonly Brush MeterOk = B(0xFF, 0xC5, 0x31);
    public static readonly Brush MeterOff = B(0x28, 0x56, 0x53);
    public static readonly Brush LedOn = B(0x5A, 0xD6, 0xA0);
    public static readonly Brush LedOff = B(0xFF, 0x5A, 0x52);
    public static readonly Brush Idle = B(0x7E, 0x91, 0x8F);
    public static readonly Brush Accent = B(0xFF, 0x9A, 0x3D);
    public static readonly Brush Teal = B(0x6C, 0xC5, 0xEE);
    public static readonly Brush Indigo = B(0x0F, 0x4A, 0x45);
    public static readonly Brush Danger = B(0xC2, 0x2F, 0x34);
    public static readonly Brush WarnField = B(0xFF, 0xF1, 0xDC);
    public static readonly Brush Selected = B(0x0F, 0x33, 0x38);

    // With a base address: given the whole address as one string, code (unlike XAML) finds no font and falls back to Malgun Gothic.
    public static readonly FontFamily Ui = new(new Uri("pack://application:,,,/Homebase.Tray;component/"), "./Fonts/#SUITE, Malgun Gothic");

    /// <summary>State as text on a plate: the lights above are too pale to read there.</summary>
    public static readonly Brush OnlineInk = B(0x14, 0x78, 0x4F);
    public static readonly Brush WaitInk = B(0xA8, 0x54, 0x00);

    /// <summary>A house's walls, and a window or door with its light off.</summary>
    public static readonly Brush HouseWall = B(0x1F, 0x55, 0x53);
    public static readonly Brush HouseDark = B(0x0D, 0x2B, 0x2D);
    public static readonly Brush HouseTrim = B(0x2B, 0x6A, 0x67);

    /// <summary>The light by load: lamp yellow, orange from 75 %, red from 90 % (the phone's thresholds).</summary>
    public static Brush Load(double pct) => pct >= 90 ? LedOff : pct >= 75 ? Accent : MeterOk;

    /// <summary>Battery colour: red below 15 %, amber below 30 %, green otherwise.</summary>
    public static Brush Battery(int pct) => pct < 15 ? LedOff : pct < 30 ? Accent : LedOn;

    public static Brush WithAlpha(Brush b, byte alpha)
    {
        var c = ((SolidColorBrush)b).Color;
        var x = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        x.Freeze();
        return x;
    }

    private static Brush B(byte r, byte g, byte b)
    {
        var x = new SolidColorBrush(Color.FromRgb(r, g, b));
        x.Freeze();
        return x;
    }

    // ── Small element factories, so the detail builders read like layout ──

    public static TextBlock Text(string text, double size = 12, Brush? fg = null, FontWeight? weight = null, bool wrap = false) => new()
    {
        Text = text,
        FontFamily = Ui,
        FontSize = size,
        Foreground = fg ?? Ink,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    /// <summary>Small bold label (a slab cell's caption, a section heading).</summary>
    public static TextBlock Label(string text, Brush? fg = null, double size = 11) =>
        Text(text, size, fg ?? InkSoft, FontWeights.SemiBold);

    /// <summary>An instrument readout: bold, tabular digits so values don't jitter every second.</summary>
    public static TextBlock Readout(string text, double size = 14, Brush? fg = null)
    {
        var t = Text(text, size, fg ?? OnSlab, FontWeights.ExtraBold);
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    public static Ellipse Led(Brush fill, double size = 8) => new()
    {
        Width = size,
        Height = size,
        Fill = fill,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Border Card(UIElement child, Thickness? padding = null, Brush? background = null) => new()
    {
        Background = background ?? Plate,
        BorderBrush = Hairline,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = padding ?? new Thickness(14, 12, 14, 12),
        Child = child,
    };

    public static Border SlabPanel(UIElement child) => new()
    {
        Background = Slab,
        CornerRadius = new CornerRadius(18),
        Padding = new Thickness(20, 18, 20, 18),
        Child = child,
    };

    public static Border Cell(UIElement child) => new()
    {
        Background = SlabRaised,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(11, 9, 11, 9),
        Child = child,
    };

    /// <summary>A rounded pill (status chips, kind badges).</summary>
    public static Border Pill(string text, Brush background, Brush foreground, double size = 10.5) => new()
    {
        Background = background,
        CornerRadius = new CornerRadius(9),
        Padding = new Thickness(8, 2, 8, 3),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Text(text, size, foreground, FontWeights.SemiBold),
    };

    public static Grid Columns(params GridLength[] widths)
    {
        var g = new Grid();
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    public static T At<T>(T element, int column, int row = 0) where T : UIElement
    {
        Grid.SetColumn(element, column);
        Grid.SetRow(element, row);
        return element;
    }

    public static GridLength Star(double n = 1) => new(n, GridUnitType.Star);
    public static GridLength Px(double n) => new(n);
    public static GridLength Auto => GridLength.Auto;

    /// <summary>Monitor and phone outlines for the device list and page header.</summary>
    public static Path Glyph(bool pc, Brush stroke, double size = 18) => new()
    {
        Data = Geometry.Parse(pc
            ? "M2,3 H22 V16 H2 Z M9,20 H15 M12,16 V20"
            : "M7,2 H17 A2,2 0 0 1 19,4 V20 A2,2 0 0 1 17,22 H7 A2,2 0 0 1 5,20 V4 A2,2 0 0 1 7,2 Z M11,18.5 H13"),
        Stroke = stroke,
        StrokeThickness = 1.8,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Stretch = Stretch.Uniform,
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center,
    };
}

/// <summary>A rolling trace of the last <see cref="Capacity"/> values (the phone's 60-second strips).</summary>
internal sealed class TraceView : FrameworkElement
{
    private IReadOnlyList<double> _values = Array.Empty<double>();

    public Brush Stroke { get; set; } = Hb.MeterOk;
    public int Capacity { get; set; } = 60;

    /// <summary>Fixed top of the scale (100 for percentages); NaN scales to the largest value shown.</summary>
    public double Max { get; set; } = double.NaN;

    public void SetValues(IReadOnlyList<double> values)
    {
        _values = values;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (_values.Count < 2) return;
        var max = double.IsNaN(Max) ? Math.Max(_values.Max(), 1) : Max;
        var step = w / (Capacity - 1);
        var start = w - step * (_values.Count - 1);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            Point P(int i) => new(start + i * step, h - 1 - Math.Clamp(_values[i] / max, 0, 1) * (h - 2));
            l.BeginFigure(P(0), false, false);
            a.BeginFigure(new Point(start, h), true, true);
            a.LineTo(P(0), false, false);
            for (var i = 1; i < _values.Count; i++)
            {
                l.LineTo(P(i), true, true);
                a.LineTo(P(i), false, false);
            }
            a.LineTo(new Point(w, h), false, false);
        }
        line.Freeze();
        area.Freeze();
        dc.DrawGeometry(Hb.WithAlpha(Stroke, 0x38), null, area);
        var pen = new Pen(Stroke, 1.4) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>A 270° arc gauge (a phone's battery) with its value in the middle.</summary>
internal sealed class RingGauge : FrameworkElement
{
    private double _value;
    private Brush _brush = Hb.MeterOk;

    public double Thickness { get; set; } = 9;

    public void Set(double pct, Brush brush)
    {
        _value = Math.Clamp(pct, 0, 100);
        _brush = brush;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / 2 - Thickness / 2;
        DrawArc(dc, c, r, 135, 270, Hb.MeterOff);
        if (_value > 0.5) DrawArc(dc, c, r, 135, 270 * _value / 100, _brush);
    }

    private void DrawArc(DrawingContext dc, Point c, double r, double startDeg, double sweepDeg, Brush brush)
    {
        static Point On(Point c, double r, double deg) =>
            new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(On(c, r, startDeg), false, false);
            ctx.ArcTo(On(c, r, startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>
/// A building seen from the front, its windows the load: the share of windows with a light on is the percentage,
/// filled from the ground floor up (the phone app's Building). Drawn on a wall.
/// </summary>
internal sealed class BuildingGauge : FrameworkElement
{
    private const int Cols = 5, Rows = 8;
    private double _value;
    private Brush _brush = Hb.MeterOk;

    /// <summary>A gable roof in the action's green, or a flat one.</summary>
    public bool Gable { get; set; }

    public BuildingGauge()
    {
        Width = 62;
        Height = 124;
    }

    public void Set(double pct, Brush brush)
    {
        _value = Math.Clamp(pct, 0, 100);
        _brush = brush;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 12 || h <= 40) return;
        const double over = 4, top = 22;
        var body = new Rect(over, top, w - 2 * over, h - top);
        dc.DrawRectangle(Hb.HouseWall, null, new Rect(w * 0.64, 5, w * 0.14, top));
        dc.DrawRectangle(Hb.HouseWall, null, body);
        if (Gable)
        {
            var roof = new StreamGeometry();
            using (var g = roof.Open())
            {
                g.BeginFigure(new Point(0, top + 1), true, true);
                g.LineTo(new Point(w / 2, 0), false, false);
                g.LineTo(new Point(w, top + 1), false, false);
            }
            roof.Freeze();
            dc.DrawGeometry(Hb.HouseTrim, null, roof);
        }
        else dc.DrawRoundedRectangle(Hb.HouseTrim, null, new Rect(over / 2, top - 6, w - over, 7), 1.5, 1.5);
        var pad = body.Width * 0.1;
        Panes.Draw(dc, new Rect(body.X + pad, body.Y + pad * 1.2, body.Width - 2 * pad, body.Height - pad * 2.2), Cols, Rows, _value, _brush, Hb.HouseDark, 3, 3);
    }
}

/// <summary>Rows of windows, the lowest ones lit.</summary>
internal static class Panes
{
    /// <summary>How many of <paramref name="panes"/> windows are lit: none only at zero, so a PC that is on never looks dark.</summary>
    public static int Lit(double pct, int panes) => pct <= 0 ? 0 : Math.Clamp((int)Math.Round(pct / 100 * panes), 1, panes);

    public static void Draw(DrawingContext dc, Rect area, int cols, int rows, double pct, Brush on, Brush off, double gapX, double gapY)
    {
        var lit = Lit(pct, cols * rows);
        double w = (area.Width - gapX * (cols - 1)) / cols, h = (area.Height - gapY * (rows - 1)) / rows;
        if (w <= 0 || h <= 0) return;
        for (var i = 0; i < cols * rows; i++)
        {
            var at = new Rect(area.X + i % cols * (w + gapX), area.Bottom - h - i / cols * (h + gapY), w, h);
            dc.DrawRoundedRectangle(i < lit ? on : off, null, at, 1, 1);
        }
    }
}

/// <summary>One PC as a house: its colour on the roof, its CPU load in the windows, the door lit while it answers.</summary>
internal sealed class DeviceHouse : FrameworkElement
{
    private readonly bool _online;
    private readonly double? _cpu;

    public DeviceHouse(bool online, double? cpuPct, double width)
    {
        (_online, _cpu) = (online, cpuPct);
        Width = width;
        Height = width * 1.12;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, eaves = h * 0.42;
        if (w <= 0 || h <= 0) return;
        var roof = _online ? Hb.HouseTrim : Hb.Idle;
        dc.DrawRectangle(roof, null, new Rect(w * 0.68, h * 0.08, w * 0.12, h * 0.25));
        dc.DrawRoundedRectangle(Hb.HouseWall, null, new Rect(w * 0.1, h * 0.34, w * 0.8, h * 0.66), w * 0.045, w * 0.045);
        var tip = new StreamGeometry();
        using (var g = tip.Open())
        {
            g.BeginFigure(new Point(w / 2, h * 0.02), true, true);
            g.LineTo(new Point(w * 0.99, eaves), true, true);
            g.LineTo(new Point(w * 0.01, eaves), true, true);
        }
        tip.Freeze();
        dc.DrawGeometry(roof, null, tip);
        Panes.Draw(dc, new Rect(w * 0.18, h * 0.49, w * 0.64, h * 0.27), 4, 2, _online ? _cpu ?? 0 : 0, Hb.Load(_cpu ?? 0), Hb.HouseDark, w * 0.05, h * 0.045);
        dc.DrawRoundedRectangle(_online ? Hb.MeterOk : Hb.HouseDark, null, new Rect(w * 0.41, h * 0.82, w * 0.18, h * 0.18), w * 0.03, w * 0.03);
    }
}

/// <summary>A row of windows (drives, memory, storage): the lit ones are how full it is.</summary>
internal sealed class MeterBar : FrameworkElement
{
    private double _value;
    private Brush _brush = Hb.MeterOk;

    public MeterBar()
    {
        Height = 14;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void Set(double pct, Brush brush)
    {
        _value = Math.Clamp(pct, 0, 100);
        _brush = brush;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRoundedRectangle(Hb.HouseDark, null, new Rect(0, 0, w, h), 4, 4);
        var windows = Math.Clamp((int)(w / 11), 8, 40);
        Panes.Draw(dc, new Rect(3, 3, w - 6, h - 6), windows, 1, _value, _brush, Hb.MeterOff, 2, 0);
    }
}

/// <summary>Number formatting shared by the device page (Korean-first, like the phone app's Fmt).</summary>
internal static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Pct(double v) => v.ToString(v < 10 ? "0.0" : "0", Inv) + "%";

    public static string Gb(long bytes) => (bytes / 1073741824.0).ToString(bytes >= 100L * 1073741824 ? "0" : "0.0", Inv) + " GB";

    public static string Bytes(long bytes) => bytes switch
    {
        >= 1073741824 => (bytes / 1073741824.0).ToString("0.0", Inv) + " GB",
        >= 1048576 => (bytes / 1048576.0).ToString(bytes >= 100 * 1048576L ? "0" : "0.0", Inv) + " MB",
        >= 1024 => (bytes / 1024.0).ToString("0", Inv) + " KB",
        _ => bytes.ToString(Inv) + " B",
    };

    public static string Rate(long bps) => bps switch
    {
        >= 1048576 => (bps / 1048576.0).ToString(bps >= 100 * 1048576L ? "0" : "0.0", Inv) + " MB/s",
        >= 1024 => (bps / 1024.0).ToString("0", Inv) + " KB/s",
        _ => bps.ToString(Inv) + " B/s",
    };

    public static string Ms(double ms) => ms.ToString(ms < 10 ? "0.0" : "0", Inv) + " ms";

    public static string Temp(double c) => c.ToString("0", Inv) + "°C";

    /// <summary>Battery watts without their sign (M-97): "18.2 W", "120 W".</summary>
    public static string Watts(double w)
    {
        var a = Math.Abs(w);
        return a.ToString(a < 100 ? "0.0" : "0", Inv) + " W";
    }

    /// <summary>
    /// Battery watts worth showing (M-97): null below 0.1 W either way — a full battery on its charger reads 0,
    /// and a reading that small says nothing about charging speed.
    /// </summary>
    public static double? BatteryPower(double? w) => w is { } x && Math.Abs(x) >= 0.1 ? x : null;

    public static string Uptime(long sec)
    {
        var t = TimeSpan.FromSeconds(sec);
        return t.TotalDays >= 1 ? L.DetUptimeDays((int)t.TotalDays, t.Hours) : L.DetUptimeHours((int)t.TotalHours, t.Minutes);
    }

    public static string Ago(DateTimeOffset at, DateTimeOffset now)
    {
        var t = now - at;
        return t.TotalSeconds < 45 ? L.DevJustNow
            : t.TotalHours < 1 ? L.DevMinutes(Math.Max(1, (int)t.TotalMinutes))
            : t.TotalDays < 1 ? L.DevHours((int)t.TotalHours)
            : L.DevDays((int)t.TotalDays);
    }

    public static string Duration(long sec)
    {
        var t = TimeSpan.FromSeconds(sec);
        return t.TotalHours >= 1 ? L.DetHoursMinutes((int)t.TotalHours, t.Minutes) : L.DetMinutesOnly(Math.Max(1, t.Minutes));
    }
}
