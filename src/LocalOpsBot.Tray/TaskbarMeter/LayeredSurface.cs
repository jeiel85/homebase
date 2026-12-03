using System.Drawing;
using System.Drawing.Imaging;
using static LocalOpsBot.Tray.TaskbarMeter.MeterNative;

namespace LocalOpsBot.Tray.TaskbarMeter;

/// <summary>
/// A per-pixel-alpha picture for one layered window: GDI+ draws straight into a top-down 32-bit DIB section, which
/// <c>UpdateLayeredWindow</c> then shows. The DIB is kept and only remade when the size changes.
/// </summary>
internal sealed class LayeredSurface : IDisposable
{
    private IntPtr _dc, _dib, _old, _bits;
    private int _width, _height;
    private byte _opacity = 255;

    /// <summary>Draws and shows the picture; false when Windows refused it (the window is not layered, or out of memory).</summary>
    public bool Present(IntPtr hwnd, int width, int height, Action<Graphics> draw)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0) return true;
        Ensure(width, height);
        if (_bits == IntPtr.Zero) return false;
        using (var bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, _bits))
        using (var g = MeterPainter.Prepare(bitmap))
            draw(g);
        return Show(hwnd);
    }

    /// <summary>
    /// Shows the last picture again at <paramref name="opacity"/> (0–255) over the whole window, without drawing it
    /// again; later pictures keep that opacity. False when there is no picture yet or Windows refused it.
    /// </summary>
    public bool SetOpacity(IntPtr hwnd, byte opacity)
    {
        _opacity = opacity;
        return hwnd != IntPtr.Zero && _bits != IntPtr.Zero && Show(hwnd);
    }

    private bool Show(IntPtr hwnd)
    {
        var size = new SIZE { Cx = _width, Cy = _height };
        var source = new POINT();
        var blend = new BLENDFUNCTION { BlendOp = 0 /* AC_SRC_OVER */, SourceConstantAlpha = _opacity, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
        return UpdateLayeredWindow(hwnd, IntPtr.Zero, IntPtr.Zero, ref size, _dc, ref source, 0, ref blend, ULW_ALPHA);
    }

    private void Ensure(int width, int height)
    {
        if (_bits != IntPtr.Zero && width == _width && height == _height) return;
        Release();
        _dc = CreateCompatibleDC(IntPtr.Zero);
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down, as GDI+ expects with a positive stride
            biPlanes = 1,
            biBitCount = 32,
        };
        _dib = CreateDIBSection(_dc, ref header, 0, out _bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero)
        {
            _bits = IntPtr.Zero;
            return;
        }
        _old = SelectObject(_dc, _dib);
        _width = width;
        _height = height;
    }

    private void Release()
    {
        if (_dc != IntPtr.Zero)
        {
            if (_old != IntPtr.Zero) SelectObject(_dc, _old);
            DeleteDC(_dc);
        }
        if (_dib != IntPtr.Zero) DeleteObject(_dib);
        _dc = _dib = _old = _bits = IntPtr.Zero;
        _width = _height = 0;
    }

    public void Dispose() => Release();
}
