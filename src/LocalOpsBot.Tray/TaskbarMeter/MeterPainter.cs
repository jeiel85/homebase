using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using LocalOpsBot.Infrastructure.Windows;

namespace LocalOpsBot.Tray.TaskbarMeter;

/// <summary>The meter's colours on a dark or a light taskbar (Windows' "default app mode" for the taskbar).</summary>
internal sealed record MeterTheme(
    Color Fg, Color Dim, Color Hot, Color Bar, Color Track, Color Hover,
    Color PillBg, Color PillLine, Color CardBg, Color CardLine, Color CardDim, Color Backdrop)
{
    public static readonly MeterTheme Dark = new(
        Fg: Color.White,
        Dim: Color.FromArgb(158, 255, 255, 255),
        Hot: Color.FromArgb(0xFF, 0xB5, 0x47),
        Bar: Color.FromArgb(0x8F, 0xB4, 0xFF),
        Track: Color.FromArgb(46, 255, 255, 255),
        Hover: Color.FromArgb(22, 255, 255, 255),
        PillBg: Color.FromArgb(214, 32, 32, 32),
        PillLine: Color.FromArgb(40, 255, 255, 255),
        CardBg: Color.FromArgb(0x2B, 0x2B, 0x2B),
        CardLine: Color.FromArgb(0x45, 0x45, 0x45),
        CardDim: Color.FromArgb(0xC8, 0xC8, 0xC8),
        Backdrop: Color.FromArgb(0x1C, 0x1C, 0x1C));

    public static readonly MeterTheme Light = new(
        Fg: Color.FromArgb(0x1A, 0x1A, 0x1A),
        Dim: Color.FromArgb(158, 0, 0, 0),
        Hot: Color.FromArgb(0xA8, 0x4F, 0x00),
        Bar: Color.FromArgb(0x3D, 0x63, 0xC9),
        Track: Color.FromArgb(36, 0, 0, 0),
        Hover: Color.FromArgb(16, 0, 0, 0),
        PillBg: Color.FromArgb(224, 250, 250, 250),
        PillLine: Color.FromArgb(32, 0, 0, 0),
        CardBg: Color.FromArgb(0xF9, 0xF9, 0xF9),
        CardLine: Color.FromArgb(0xD6, 0xD6, 0xD6),
        CardDim: Color.FromArgb(0x5A, 0x5A, 0x5A),
        Backdrop: Color.FromArgb(0xEE, 0xEE, 0xEE));
}

/// <summary>
/// Draws the meter (and its hover card) with GDI+ into a transparent bitmap. Every width comes from the widest text a
/// value can take (<see cref="MeterFormat"/>' templates), so the meter keeps one size while its numbers change. Sizes
/// are device pixels: <c>scale</c> is the DPI over 96.
/// </summary>
internal sealed class MeterPainter : IDisposable
{
    private const float Gap = 10, LabelGap = 4, BarWidth = 6, BarGap = 8, BarLabelGap = 2;

    private readonly Font _label, _value, _small, _card, _cardBold;
    private readonly StringFormat _fmt;
    private readonly Bitmap _probe = new(1, 1);
    private readonly Graphics _measure;
    private readonly float _pctW, _rateW, _shortW;

    public float Scale { get; }
    public float LineHeight { get; }
    private readonly float _barHeight, _smallHeight;

    /// <param name="scale">DPI / 96.</param>
    /// <param name="fontPx">Text size in device-independent pixels: 12 on a normal taskbar, 11 on a small one.</param>
    public MeterPainter(float scale, float fontPx = 12)
    {
        Scale = scale;
        _label = MakeFont("Segoe UI", fontPx * scale, FontStyle.Regular);
        _value = MakeFont("Segoe UI Semibold", fontPx * scale, FontStyle.Regular, fallbackStyle: FontStyle.Bold);
        _small = MakeFont("Segoe UI", (fontPx - 2) * scale, FontStyle.Regular);
        // The card speaks the UI language: Segoe UI has no Hangul and GDI+ does not fall back, so Korean gets Malgun Gothic.
        var cardFamily = L.IsKorean ? "Malgun Gothic" : "Segoe UI";
        _card = MakeFont(cardFamily, 12 * scale, FontStyle.Regular);
        _cardBold = MakeFont(cardFamily, 12 * scale, FontStyle.Bold);
        _fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        _fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        _measure = Graphics.FromImage(_probe);
        _measure.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        LineHeight = MathF.Round(fontPx * 1.25f * scale);
        _barHeight = MathF.Round((fontPx + 10) * scale);
        _smallHeight = MathF.Round((fontPx - 2) * 1.25f * scale);
        _pctW = Widest(MeterFormat.PctTemplates, _value);
        _rateW = Widest(MeterFormat.RateTemplates, _value);
        _shortW = Widest(MeterFormat.ShortRateTemplates, _value);
    }

    private static Font MakeFont(string family, float px, FontStyle style, FontStyle? fallbackStyle = null)
    {
        try { return new Font(new FontFamily(family), px, style, GraphicsUnit.Pixel); }
        catch (ArgumentException)
        {
            // Not installed (a trimmed Windows): the UI font in the closest style.
            return new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, px, fallbackStyle ?? style, GraphicsUnit.Pixel);
        }
    }

    private float Width(string text, Font font) => _measure.MeasureString(text, font, PointF.Empty, _fmt).Width;

    private float Widest(IEnumerable<string> texts, Font font) => texts.Max(t => Width(t, font));

    // ── The meter ──

    /// <summary>The content's size for these settings, without any padding.</summary>
    public SizeF Measure(MeterSettings s) => Run(null, s, Empty, PointF.Empty, 0, MeterTheme.Dark);

    /// <summary>Draws the content with its left edge at <paramref name="left"/>, centred in a band <paramref name="height"/> tall.</summary>
    public void Draw(Graphics g, MeterSettings s, SystemMeterReading r, float left, float top, float height, MeterTheme theme) =>
        Run(g, s, r, new PointF(left, top), height, theme);

    private static readonly SystemMeterReading Empty = new(null, null, null, null, null, null, null, null);

    private SizeF Run(Graphics? g, MeterSettings s, SystemMeterReading r, PointF at, float band, MeterTheme theme)
    {
        return s.Shape switch
        {
            MeterShape.OneLine => OneLine(g, s, r, at, band, theme),
            MeterShape.Bars => Bars(g, s, r, at, band, theme),
            _ => TwoLines(g, s, r, at, band, theme),
        };
    }

    private SizeF TwoLines(Graphics? g, MeterSettings s, SystemMeterReading r, PointF at, float band, MeterTheme theme)
    {
        var rows = new List<(IReadOnlyList<MeterCell> Cells, float ValueW)>(2);
        var pct = MeterFormat.Percents(s, r);
        var net = MeterFormat.Network(s, r);
        if (pct.Count > 0) rows.Add((pct, _pctW));
        if (net.Count > 0) rows.Add((net, _rateW));
        var height = rows.Count * LineHeight;
        var y = at.Y + (band - height) / 2;
        float width = 0;
        foreach (var (cells, valueW) in rows)
        {
            width = Math.Max(width, Row(g, cells, valueW, at.X, y, theme));
            y += LineHeight;
        }
        return new SizeF(MathF.Ceiling(width), height);
    }

    private SizeF OneLine(Graphics? g, MeterSettings s, SystemMeterReading r, PointF at, float band, MeterTheme theme)
    {
        var y = at.Y + (band - LineHeight) / 2;
        var x = at.X;
        var pct = MeterFormat.Percents(s, r);
        var net = MeterFormat.Network(s, r, compact: true);
        var w = Row(g, pct, _pctW, x, y, theme);
        if (pct.Count > 0 && net.Count > 0) w += Gap * Scale;
        w += Row(g, net, _shortW, at.X + w, y, theme, labelGap: 2);
        return new SizeF(MathF.Ceiling(w), LineHeight);
    }

    private SizeF Bars(Graphics? g, MeterSettings s, SystemMeterReading r, PointF at, float band, MeterTheme theme)
    {
        var pct = MeterFormat.Percents(s, r, bars: true);
        var net = MeterFormat.Network(s, r);
        var barBlock = _barHeight + BarLabelGap * Scale + _smallHeight;
        var netBlock = net.Count * LineHeight;
        var height = Math.Max(pct.Count > 0 ? barBlock : 0, netBlock);
        var x = at.X;

        var top = at.Y + (band - barBlock) / 2;
        foreach (var c in pct)
        {
            var labelW = Width(c.Label, _small);
            var col = Math.Max(BarWidth * Scale, labelW);
            if (g is not null)
            {
                var barX = x + (col - BarWidth * Scale) / 2;
                var track = new RectangleF(barX, top, BarWidth * Scale, _barHeight);
                using (var b = new SolidBrush(theme.Track)) FillRounded(g, b, track, 1.5f * Scale);
                if (c.Fraction is { } f && f > 0)
                {
                    var h = Math.Max(1.5f * Scale, _barHeight * (float)f);
                    using var fill = new SolidBrush(c.Hot ? theme.Hot : theme.Bar);
                    FillRounded(g, fill, new RectangleF(barX, top + _barHeight - h, BarWidth * Scale, h), 1.5f * Scale);
                }
                using var dim = new SolidBrush(theme.Dim);
                g.DrawString(c.Label, _small, dim, x + (col - labelW) / 2, top + _barHeight + BarLabelGap * Scale, _fmt);
            }
            x += col + BarGap * Scale;
        }
        if (pct.Count > 0) x -= BarGap * Scale;

        if (net.Count > 0)
        {
            if (pct.Count > 0) x += Gap * Scale;
            var y = at.Y + (band - netBlock) / 2;
            float w = 0;
            foreach (var c in net)
            {
                w = Math.Max(w, Row(g, [c], _rateW, x, y, theme));
                y += LineHeight;
            }
            x += w;
        }
        return new SizeF(MathF.Ceiling(x - at.X), height);
    }

    /// <summary>One row of cells: "LABEL value", values right-aligned in their template width. Returns the row's width.</summary>
    private float Row(Graphics? g, IReadOnlyList<MeterCell> cells, float valueW, float x, float y, MeterTheme theme, float labelGap = LabelGap)
    {
        var start = x;
        for (var i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            var labelW = Width(c.Label, _label);
            if (g is not null)
            {
                var textY = y + (LineHeight - _value.GetHeight()) / 2;
                using var dim = new SolidBrush(theme.Dim);
                g.DrawString(c.Label, _label, dim, x, textY, _fmt);
                var vw = Width(c.Value, _value);
                using var fg = new SolidBrush(c.Hot ? theme.Hot : theme.Fg);
                g.DrawString(c.Value, _value, fg, x + labelW + labelGap * Scale + valueW - vw, textY, _fmt);
            }
            x += labelW + labelGap * Scale + valueW;
            if (i < cells.Count - 1) x += Gap * Scale;
        }
        return x - start;
    }

    // ── The hover card ──

    private const float CardPad = 12, CardRow = 19, CardColGap = 14;

    public SizeF MeasureCard(IReadOnlyList<(string Label, string Value)> rows, string title, string hint) =>
        Card(null, rows, title, hint, MeterTheme.Dark, SizeF.Empty);

    public void DrawCard(Graphics g, IReadOnlyList<(string Label, string Value)> rows, string title, string hint, MeterTheme theme, SizeF size) =>
        Card(g, rows, title, hint, theme, size);

    private SizeF Card(Graphics? g, IReadOnlyList<(string Label, string Value)> rows, string title, string hint, MeterTheme theme, SizeF size)
    {
        var pad = CardPad * Scale;
        var rowH = MathF.Round(CardRow * Scale);
        var labelCol = rows.Count == 0 ? 0 : rows.Max(r => Width(r.Label, _card));
        var valueCol = rows.Count == 0 ? 0 : rows.Max(r => Width(r.Value, _card));
        var inner = Math.Max(Math.Max(Width(title, _cardBold), labelCol + CardColGap * Scale + valueCol), Width(hint, _card));
        var height = pad + rowH + 4 * Scale + rows.Count * rowH + 7 * Scale + 1 + 6 * Scale + rowH + pad - 4 * Scale;
        var result = new SizeF(MathF.Ceiling(inner + 2 * pad), MathF.Ceiling(height));
        if (g is null) return result;

        var box = new RectangleF(0.5f, 0.5f, size.Width - 1, size.Height - 1);
        using (var bg = new SolidBrush(theme.CardBg)) FillRounded(g, bg, box, 7 * Scale);
        using (var line = new Pen(theme.CardLine, 1)) DrawRounded(g, line, box, 7 * Scale);

        using var fg = new SolidBrush(theme.Fg);
        using var dim = new SolidBrush(theme.CardDim);
        var y = pad - 3 * Scale;
        g.DrawString(title, _cardBold, fg, pad, y, _fmt);
        y += rowH + 4 * Scale;
        foreach (var (label, value) in rows)
        {
            g.DrawString(label, _card, dim, pad, y, _fmt);
            g.DrawString(value, _card, fg, pad + labelCol + CardColGap * Scale, y, _fmt);
            y += rowH;
        }
        y += 4 * Scale;
        using (var sep = new Pen(theme.CardLine, 1)) g.DrawLine(sep, pad, y, size.Width - pad, y);
        y += 6 * Scale;
        g.DrawString(hint, _card, dim, pad, y, _fmt);
        return result;
    }

    // ── Shapes ──

    public static void FillRounded(Graphics g, Brush brush, RectangleF r, float radius)
    {
        using var path = Rounded(r, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRounded(Graphics g, Pen pen, RectangleF r, float radius)
    {
        using var path = Rounded(r, radius);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>A transparent 32-bit premultiplied bitmap ready to draw on, as the layered windows and the preview use.</summary>
    public static Graphics Prepare(Bitmap bitmap)
    {
        var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        // Grayscale anti-aliasing: ClearType needs an opaque background, and the meter's is see-through.
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.CompositingQuality = CompositingQuality.HighQuality;
        return g;
    }

    public static Bitmap NewBitmap(int width, int height) => new(Math.Max(1, width), Math.Max(1, height), PixelFormat.Format32bppPArgb);

    public void Dispose()
    {
        _label.Dispose();
        _value.Dispose();
        _small.Dispose();
        _card.Dispose();
        _cardBold.Dispose();
        _fmt.Dispose();
        _measure.Dispose();
        _probe.Dispose();
    }
}
