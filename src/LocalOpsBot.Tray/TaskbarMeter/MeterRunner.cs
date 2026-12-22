using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using LocalOpsBot.Infrastructure.Windows;
using LocalOpsBot.Tray.Services;
using static LocalOpsBot.Tray.TaskbarMeter.MeterNative;

namespace LocalOpsBot.Tray.TaskbarMeter;

internal enum MeterMode { Off, Taskbar, AboveClock, Desktop }

/// <summary>Why a meter meant for the taskbar or the desktop floats above the clock instead.</summary>
internal enum MeterFallback { None, NoTaskbar, Vertical, AttachFailed, NoRoom, NoDesktop }

internal readonly record struct MeterState(MeterMode Mode, MeterFallback Fallback = MeterFallback.None);

/// <summary>
/// The meter's own thread and windows (DECISIONS M-83). On the taskbar the meter is a child window of
/// <c>Shell_TrayWnd</c>: it moves, hides and stacks with the taskbar by itself, with no fight over "always on top".
/// A child window of another process shares that thread's input with Explorer, so a hang here could stall the taskbar:
/// this thread does nothing but read a few counters and draw, never waits on anything else, and all the tray's work
/// stays on the WPF thread. Above the clock the meter is a click-through top-most window instead. On the desktop it is a
/// child of the window that draws the wallpaper, under the icons, so it looks part of the wallpaper (DECISIONS M-98).
/// </summary>
internal sealed class MeterRunner
{
    private const string HostClass = "Homebase.TaskbarMeter.Host", MeterClass = "Homebase.TaskbarMeter", CardClass = "Homebase.TaskbarMeter.Card";
    private const uint WmApply = WM_APP + 1, WmMove = WM_APP + 2;
    private static readonly IntPtr TickTimer = 1, CardTimer = 2, HoverTimer = 3, DragTimer = 4;
    private const uint TickMs = 1000, CardDelayMs = 450, HoverMs = 50, DragMs = 15;

    // Above the clock the meter lets clicks through, so it gets no mouse messages: every 50 ms it looks where the pointer
    // and the keyboard caret are instead, and fades as either comes within FadeZone (logical pixels), gone when one is
    // on it, so what is under it shows through. Opacity moves at most FadeStepAlpha a look (gone to shown in ~250 ms).
    private const int FadeZone = 48;
    private const int FadeStepAlpha = 60;
    private static readonly TimeSpan AttachRetry = TimeSpan.FromMinutes(1);

    // On the desktop: a little larger than on the taskbar, and further from the corner, like a desktop widget.
    private const float DesktopFontPx = 14f;
    private const int DesktopMargin = 16;

    // Moving the desktop meter (M-99): it can't take the mouse under the icons, so for a while it floats as an ordinary
    // window to drag (or to move with the arrow keys); dropping it puts it back on the desktop there. Untouched this long,
    // it goes back unmoved.
    private static readonly TimeSpan MoveTimeout = TimeSpan.FromMinutes(1);
    private const int NudgeStep = 10;                 // logical pixels an arrow key moves it; 1 with Shift
    private static readonly Color MoveOutline = Color.FromArgb(255, 74, 158, 255);

    /// <summary>Design preview only (<c>--show-card</c>): the hover card stays up without a mouse over the meter.</summary>
    internal static bool PreviewCard;

    // The window classes point at this delegate for the life of the process.
    private static readonly WndProc Proc = WindowProc;
    private static readonly object RegisterGate = new();
    private static bool _registered;
    [ThreadStatic] private static MeterRunner? t_runner;

    private readonly Action<MeterRunner, MeterState> _stateChanged;
    private readonly Thread _thread;
    private volatile IntPtr _host;
    private volatile bool _stopRequested;

    private IntPtr _instance, _meter, _card, _parent;
    private bool _embedded, _desktop, _cardShown, _hidden;
    private IntPtr _layerAfter;                       // on the desktop: the sibling the meter sits just below
    private long _desktopFailedAt;
    private Bitmap? _desktopFrame;                    // on the desktop: the picture WM_PAINT shows
    private (int W, int H) _regionSize;
    private bool _moving;
    private long _moveTouchedAt;
    private (int X, int Y) _grab;                     // moving: where in the meter it was picked up
    private (int X, int Y) _moveFrom;                 // moving: where it was lifted from
    private string? _screen;                          // on the desktop: the device name of its monitor today
    private bool _screenKnown;
    private uint _moveDpi;                            // moving: the scale its monitor had when it was lifted
    private MeterSettings _s = new();
    private SystemMeterSampler? _sampler;
    private SystemMeterReading _reading = new(null, null, null, null, null, null, null, null);
    private MeterPainter? _painter;
    private (float Scale, float Font) _painterKey;
    private readonly LayeredSurface _meterSurface = new(), _cardSurface = new();
    private MeterTheme _theme = MeterTheme.Dark;
    private MeterState _state;
    private uint _taskbarCreated;
    private int _ticks, _errors;
    private IntPtr _attachFailedFor;
    private long _attachFailedAt;

    private TaskbarInfo? _taskbar;
    private float _scale = 1;
    private int _pad;
    private RECT _rect;                               // the meter, in screen pixels
    private (int X, int Y, int W, int H) _placed = (int.MinValue, 0, 0, 0);

    private bool _hoverWatch;
    private byte _opacity = 255;

    private bool _hover, _tracking, _down, _dragging;
    private int _downX, _dragStartOffset, _offsetPx, _maxOffset;

    public MeterRunner(Action<MeterRunner, MeterState> stateChanged)
    {
        _stateChanged = stateChanged;
        _thread = new Thread(Run) { IsBackground = true, Name = "Homebase taskbar meter" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public Thread Thread => _thread;

    public void Start() => _thread.Start();

    /// <summary>The settings changed: read them again on the meter's thread.</summary>
    public void Reapply()
    {
        var host = _host;
        if (host != IntPtr.Zero) PostMessageW(host, WmApply, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Lifts the desktop meter off the desktop for dragging (Settings › 위치 옮기기).</summary>
    public void BeginMove()
    {
        var host = _host;
        if (host != IntPtr.Zero) PostMessageW(host, WmMove, IntPtr.Zero, IntPtr.Zero);
    }

    public void RequestStop()
    {
        _stopRequested = true;
        var host = _host;
        if (host != IntPtr.Zero) PostMessageW(host, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public bool Join(TimeSpan timeout) => _thread.Join(timeout);

    // ── The thread ──

    private void Run()
    {
        t_runner = this;
        try
        {
            // Explorer's taskbar is per-monitor (v2) aware; a child window has to match it, and its pixels are then real ones.
            try { SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
            catch (EntryPointNotFoundException) { /* Windows 10 before 1607: the process's own awareness */ }

            _instance = GetModuleHandleW(null);
            Register(_instance);
            _host = CreateWindowExW(WS_EX_TOOLWINDOW, HostClass, "Homebase taskbar meter", WS_POPUP, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
            if (_host == IntPtr.Zero)
            {
                TrayLog.Warn("Meter", $"The taskbar meter could not start (error {Marshal.GetLastWin32Error()}).");
                return;
            }
            _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            if (_stopRequested) PostMessageW(_host, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

            _sampler = new SystemMeterSampler();
            _theme = TaskbarProbe.LightTaskbar() ? MeterTheme.Light : MeterTheme.Dark;
            Apply();
            SetTimer(_host, TickTimer, TickMs, IntPtr.Zero);

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            TrayLog.Error("Meter", "The taskbar meter stopped", ex);
        }
        finally
        {
            Teardown();
            _sampler?.Dispose();
            _painter?.Dispose();
            _meterSurface.Dispose();
            _cardSurface.Dispose();
            _desktopFrame?.Dispose();
            t_runner = null;
            SetState(new MeterState(MeterMode.Off));
        }
    }

    private static void Register(IntPtr instance)
    {
        lock (RegisterGate)
        {
            if (_registered) return;
            var cursor = LoadCursorW(IntPtr.Zero, IDC_ARROW);
            foreach (var name in new[] { HostClass, MeterClass, CardClass })
            {
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                    hInstance = instance,
                    hCursor = cursor,
                    lpszClassName = name,
                };
                if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410 /* ERROR_CLASS_ALREADY_EXISTS */)
                    throw new InvalidOperationException($"RegisterClassEx {name} failed: {Marshal.GetLastWin32Error()}");
            }
            _registered = true;
        }
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        var runner = t_runner;
        if (runner is not null)
        {
            // Nothing may leave a window procedure: an exception crossing back into Windows ends the process.
            try
            {
                if (runner.Handle(hwnd, msg, w, l) is { } result) return result;
            }
            catch (Exception ex)
            {
                runner.Fail(ex);
            }
        }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private void Fail(Exception ex)
    {
        if (++_errors <= 3) TrayLog.Error("Meter", "Taskbar meter error", ex);
        if (_errors >= 20)
        {
            TrayLog.Warn("Meter", "The taskbar meter keeps failing; it stops until the tray starts again.");
            Teardown();
            PostQuitMessage(0);
        }
    }

    private IntPtr? Handle(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (hwnd == _host && _host != IntPtr.Zero)
        {
            switch (msg)
            {
                case WM_TIMER when w == TickTimer:
                    Tick();
                    return IntPtr.Zero;
                case WM_TIMER when w == CardTimer:
                    KillTimer(_host, CardTimer);
                    if (_hover && !_down) ShowCard();
                    return IntPtr.Zero;
                case WM_TIMER when w == HoverTimer:
                    HoverTick();
                    return IntPtr.Zero;
                case WM_TIMER when w == DragTimer:
                    DragTick();
                    return IntPtr.Zero;
                case WmApply:
                    Apply();
                    return IntPtr.Zero;
                case WmMove:
                    StartMove();
                    return IntPtr.Zero;
                case WM_SETTINGCHANGE:
                    _theme = TaskbarProbe.LightTaskbar() ? MeterTheme.Light : MeterTheme.Dark;
                    Paint();
                    return null;
                case WM_DISPLAYCHANGE:
                    _screenKnown = false;
                    if (_moving)
                    {
                        // Lifted at the old resolution and scale: put it back rather than save a spot that means nothing now.
                        CancelMove();
                        return null;
                    }
                    Place();
                    Paint();
                    return null;
                case WM_CLOSE:
                    Teardown();
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }
            if (msg == _taskbarCreated && msg != 0)
            {
                // Explorer started again: a new taskbar to join.
                DestroyMeter();
                _attachFailedFor = IntPtr.Zero;
                Place();
                Paint();
                return IntPtr.Zero;
            }
            return null;
        }

        if (hwnd == _meter && _meter != IntPtr.Zero)
        {
            switch (msg)
            {
                case WM_PAINT when _desktop:
                    PaintFromFrame();
                    return IntPtr.Zero;
                case WM_ERASEBKGND when _desktop:
                    return 1;
                case WM_MOUSEACTIVATE:
                    // Being dragged it must be the foreground window: only that one keeps the mouse once the pointer
                    // leaves it (SetCapture).
                    return _moving ? MA_ACTIVATE : MA_NOACTIVATE;
                case WM_SETCURSOR:
                    SetCursor(LoadCursorW(IntPtr.Zero, _moving ? IDC_SIZEALL : _dragging ? IDC_SIZEWE : IDC_ARROW));
                    return 1;
                case WM_MOUSEMOVE:
                    OnMouseMove();
                    return IntPtr.Zero;
                case WM_LBUTTONDOWN:
                    OnDown();
                    return IntPtr.Zero;
                case WM_LBUTTONUP:
                    OnUp();
                    return IntPtr.Zero;
                case WM_CAPTURECHANGED when _moving:
                    // Our own release clears _down first; anything else taking the mouse mid-drag drops it here.
                    if (_down) EndMove(save: true);
                    return IntPtr.Zero;
                case WM_CAPTURECHANGED:
                    if (_down && l != _meter) EndPress(click: false);
                    return IntPtr.Zero;
                case WM_MOUSELEAVE:
                    _tracking = false;
                    _hover = false;
                    KillTimer(_host, CardTimer);
                    HideCard();
                    Paint();
                    return IntPtr.Zero;
                case WM_CONTEXTMENU when _moving:
                    CancelMove();
                    return IntPtr.Zero;
                case WM_KEYDOWN when _moving:
                    OnMoveKey((int)w);
                    return IntPtr.Zero;
                case WM_CONTEXTMENU:
                    ShowMenu(l);
                    return IntPtr.Zero;
                case WM_DESTROY:
                    // Destroyed with its parent (Explorer closing): the next tick joins the new taskbar.
                    _meter = IntPtr.Zero;
                    _embedded = _desktop = _moving = false;
                    _regionSize = default;
                    _parent = IntPtr.Zero;
                    _hover = _tracking = _down = _dragging = false;
                    return null;
            }
            return null;
        }

        if (hwnd == _card && _card != IntPtr.Zero && msg == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
        return null;
    }

    // ── Settings and ticks ──

    private void Apply()
    {
        if (_moving) EndMove(save: false, place: false);
        _s = MeterPrefs.Current;
        _screenKnown = false;
        if (!_s.Shown)
        {
            // The host stops this thread; until then show nothing.
            DestroyMeter();
            return;
        }
        _reading = _sampler!.Read(_s.Parts);
        _placed = (int.MinValue, 0, 0, 0);
        Place();
        Paint();
        if (_cardShown) PaintCard();
    }

    private void Tick()
    {
        _ticks++;
        if (_ticks % 5 == 0) _theme = TaskbarProbe.LightTaskbar() ? MeterTheme.Light : MeterTheme.Dark;
        if (!_s.Shown) return;
        _reading = _sampler!.Read(_s.Parts);
        if (_moving)
        {
            // The release can still go missing (another window took the foreground mid-drag): a button no longer
            // held is a drop.
            if (_down && !ButtonHeld())
            {
                _down = false;
                ReleaseCapture();
                EndMove(save: true);
                return;
            }
            // Counted from the last drag step too, so a press whose release never came (a remote session cut off
            // mid-drag) can't keep the meter off the desktop.
            // Windows doesn't always announce a new scale on its own as a display change (#177); it was drawn for the old one.
            if (Stopwatch.GetElapsedTime(_moveTouchedAt) > MoveTimeout || TaskbarProbe.Screen(_screen).Dpi != _moveDpi) CancelMove();
            else Paint();
            return;
        }
        Place();
        Paint();
        if (PreviewCard && !_cardShown) ShowCard();
        else if (_cardShown) PaintCard();
    }

    // ── Where the meter goes ──

    private void Place()
    {
        if (!_s.Shown) return;
        var taskbar = TaskbarProbe.Find();
        _taskbar = taskbar;
        var fallback = MeterFallback.None;
        var embed = false;
        if (_s.Placement == MeterPlacement.Taskbar)
        {
            if (taskbar is not { } t) fallback = MeterFallback.NoTaskbar;
            else if (!t.Horizontal) fallback = MeterFallback.Vertical;
            else if (_attachFailedFor == t.Handle && Stopwatch.GetElapsedTime(_attachFailedAt) < AttachRetry) fallback = MeterFallback.AttachFailed;
            // Too many app buttons open to leave room: float rather than cover them (and take their clicks).
            else if (!OnTaskbar(t).Fits) fallback = MeterFallback.NoRoom;
            else embed = true;
        }
        else if (_s.Placement == MeterPlacement.Desktop)
        {
            if (OnDesktop())
            {
                SetState(new MeterState(MeterMode.Desktop));
                Position();
                return;
            }
            fallback = MeterFallback.NoDesktop;
        }

        if (embed)
        {
            var t = taskbar!.Value;
            if (_meter == IntPtr.Zero || !_embedded || _parent != t.Handle || !IsWindow(_meter) || GetParent(_meter) != t.Handle)
            {
                DestroyMeter();
                _meter = CreateWindowExW(WS_EX_LAYERED, MeterClass, null, WS_CHILD | WS_CLIPSIBLINGS, 0, 0, 1, 1,
                    t.Handle, IntPtr.Zero, _instance, IntPtr.Zero);
                if (_meter == IntPtr.Zero)
                {
                    AttachFailed(t.Handle, $"error {Marshal.GetLastWin32Error()}");
                    embed = false;
                    fallback = MeterFallback.AttachFailed;
                }
                else
                {
                    _embedded = true;
                    _parent = t.Handle;
                }
            }
        }
        if (!embed && (_meter == IntPtr.Zero || _parent != IntPtr.Zero || !IsWindow(_meter)))
        {
            DestroyMeter();
            _meter = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                MeterClass, null, WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
            _embedded = false;
            _parent = IntPtr.Zero;
        }

        SetState(new MeterState(embed ? MeterMode.Taskbar : MeterMode.AboveClock, fallback));
        Position();
    }

    /// <summary>
    /// Makes sure the meter is a child of the wallpaper window, under the desktop icons; false when that can't be done
    /// now (tried again a minute later). It takes no clicks there: the icons lie over it.
    /// </summary>
    private bool OnDesktop()
    {
        if (_desktop && _meter != IntPtr.Zero && IsWindow(_meter) && IsWindow(_parent) && GetParent(_meter) == _parent) return true;
        if (_desktopFailedAt != 0 && Stopwatch.GetElapsedTime(_desktopFailedAt) < AttachRetry) return false;

        var (layer, pending) = TaskbarProbe.WallpaperLayer();
        if (pending) return false; // above the clock until Explorer answers; asked again on the next tick
        if (layer is not { } l)
        {
            DesktopFailed("its wallpaper window wasn't found");
            return false;
        }
        DestroyMeter();
        _meter = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE, MeterClass, null, WS_CHILD | WS_CLIPSIBLINGS,
            0, 0, 1, 1, l.Parent, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_meter == IntPtr.Zero)
        {
            DesktopFailed($"error {Marshal.GetLastWin32Error()}");
            return false;
        }
        _desktop = true;
        _parent = l.Parent;
        _layerAfter = l.After;
        _desktopFailedAt = 0;
        return true;
    }

    private void DesktopFailed(string why)
    {
        if (_desktopFailedAt == 0)
            TrayLog.Warn("Meter", $"The meter could not go on the desktop ({why}); it floats above the clock and tries again in a minute.");
        _desktopFailedAt = Stopwatch.GetTimestamp();
    }

    private void AttachFailed(IntPtr taskbar, string why)
    {
        if (_attachFailedFor != taskbar)
            TrayLog.Warn("Meter", $"Windows did not let the meter onto the taskbar ({why}); it floats above the clock and tries again in a minute.");
        _attachFailedFor = taskbar;
        _attachFailedAt = Stopwatch.GetTimestamp();
    }

    private void Position()
    {
        if (_meter == IntPtr.Zero) return;
        if (_embedded && _taskbar is { } t)
        {
            var (x, w, h, max, _) = OnTaskbar(t);
            _maxOffset = max;
            if (!_dragging) _offsetPx = Math.Clamp((int)MathF.Round(_s.Offset * _scale), 0, max);

            var p = new POINT { X = t.Bounds.Left + x, Y = t.Bounds.Top };
            MapWindowPoints(IntPtr.Zero, t.Handle, ref p, 1);
            _rect = new RECT { Left = t.Bounds.Left + x, Top = t.Bounds.Top, Right = t.Bounds.Left + x + w, Bottom = t.Bounds.Bottom };
            // Moved or resized, or every few seconds anyway: on top of the taskbar's own content again.
            if (_placed != (p.X, p.Y, w, h) || _ticks % 5 == 0)
            {
                SetWindowPos(_meter, HWND_TOP, p.X, p.Y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                _placed = (p.X, p.Y, w, h);
            }
            _hidden = false;
            WatchHover(false);
            return;
        }

        if (_desktop)
        {
            PlaceOnDesktop();
            return;
        }

        var (work, _, dpi) = TaskbarProbe.PrimaryWork();
        _scale = dpi / 96f;
        var floating = Painter(_scale, 12);
        var size = floating.Measure(_s);
        _pad = (int)MathF.Round(10 * _scale);
        var padY = (int)MathF.Round(5 * _scale);
        var fw = (int)size.Width + 2 * _pad;
        var fh = (int)size.Height + 2 * padY;
        var (fx, fy) = MeterGeometry.AboveClock(work.Right, work.Bottom, fw, fh, (int)MathF.Round(8 * _scale));
        _rect = new RECT { Left = fx, Top = fy, Right = fx + fw, Bottom = fy + fh };
        if (TaskbarProbe.FullScreenBusy())
        {
            if (!_hidden) ShowWindow(_meter, SW_HIDE);
            _hidden = true;
            _placed = (int.MinValue, 0, 0, 0);
            WatchHover(false);
            return;
        }
        _hidden = false;
        // Top-most is re-asserted every second: the taskbar, also top-most, rises above it when clicked.
        SetWindowPos(_meter, HWND_TOPMOST, fx, fy, fw, fh, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _placed = (fx, fy, fw, fh);
        WatchHover(true);
    }

    /// <summary>The meter's spot on the desktop (bottom right of the primary monitor unless moved), under the icons.</summary>
    private void PlaceOnDesktop()
    {
        // Asking Windows which monitor has which name isn't free: only when the screens changed, and once a minute.
        if (!_screenKnown || _ticks % 60 == 0)
        {
            _screen = TaskbarProbe.ResolveScreen(_s.DesktopMonitorId, _s.DesktopScreen);
            _screenKnown = true;
        }
        var (work, dpi, _) = TaskbarProbe.Screen(_screen);
        var (w, h) = DesktopSize(dpi);
        var (x, y) = MeterGeometry.OnDesktop(work, w, h, (int)MathF.Round(DesktopMargin * _scale), _s.DesktopX, _s.DesktopY);
        _rect = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        // The wallpaper window spans every screen, from the virtual screen's top-left corner.
        var p = new POINT { X = x, Y = y };
        MapWindowPoints(IntPtr.Zero, _parent, ref p, 1);
        if (_placed != (p.X, p.Y, w, h) || _ticks % 5 == 0)
        {
            SetWindowPos(_meter, _layerAfter, p.X, p.Y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            _placed = (p.X, p.Y, w, h);
        }
        if (_regionSize != (w, h))
        {
            // Rounded like the pill above the clock; Windows owns the region from here on.
            var d = (int)MathF.Round(14 * _scale);
            SetWindowRgn(_meter, CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d), true);
            _regionSize = (w, h);
        }
        _hidden = false;
        WatchHover(false);
    }

    /// <summary>The desktop meter's size at a monitor's DPI; sets the painter and padding for it.</summary>
    private (int W, int H) DesktopSize(uint dpi)
    {
        _scale = dpi / 96f;
        var size = Painter(_scale, DesktopFontPx).Measure(_s);
        _pad = (int)MathF.Round(12 * _scale);
        return ((int)size.Width + 2 * _pad, (int)size.Height + 2 * (int)MathF.Round(7 * _scale));
    }

    // ── Fading above the clock ──

    /// <summary>Starts or stops watching the pointer and caret near the floating meter; stopping shows it fully again.</summary>
    private void WatchHover(bool on)
    {
        if (on == _hoverWatch) return;
        _hoverWatch = on;
        if (on)
        {
            SetTimer(_host, HoverTimer, HoverMs, IntPtr.Zero);
            return;
        }
        KillTimer(_host, HoverTimer);
        // Only remembered here: the next picture, on whichever window then shows the meter, is fully opaque.
        _opacity = 255;
        _meterSurface.SetOpacity(IntPtr.Zero, 255);
    }

    private void HoverTick()
    {
        if (_meter == IntPtr.Zero || _embedded || _hidden || _placed.X == int.MinValue)
        {
            WatchHover(false);
            return;
        }
        var zone = (int)MathF.Round(FadeZone * _scale);
        byte target = 255;
        if (GetCursorPos(out var p))
            target = MeterGeometry.OpacityAt(MeterGeometry.Gap(_rect, new RECT { Left = p.X, Top = p.Y, Right = p.X + 1, Bottom = p.Y + 1 }), zone);
        if (CaretRect() is { } caret)
            target = Math.Min(target, MeterGeometry.OpacityAt(MeterGeometry.Gap(_rect, caret), zone));
        if (_opacity == target) return;
        _opacity = MeterGeometry.FadeStep(_opacity, target, FadeStepAlpha);
        _meterSurface.SetOpacity(_meter, _opacity);
    }

    /// <summary>
    /// The keyboard caret of the app in front, in screen pixels; null when it shows none. Only apps that tell Windows
    /// where their caret is (Win32 edit boxes, and Qt, Chromium and Electron apps for accessibility) are seen.
    /// </summary>
    private static RECT? CaretRect()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(0, ref info) || info.hwndCaret == IntPtr.Zero) return null;
        var hwnd = info.hwndCaret;
        var c = info.rcCaret;
        var a = new POINT { X = c.Left, Y = c.Top };
        var b = new POINT { X = c.Left + Math.Max(1, c.Width), Y = c.Top + Math.Max(1, c.Height) };

        // rcCaret is in the caret window's own coordinates, not scaled for this thread: an app that is not per-monitor
        // DPI aware gives them at 96 DPI on a scaled screen. Map them to the screen as that window sees it, then to
        // physical pixels like the meter's own rectangle (no change for a per-monitor aware app).
        var context = GetWindowDpiAwarenessContext(hwnd);
        if (context == IntPtr.Zero) return null;
        var previous = SetThreadDpiAwarenessContext(context);
        bool mapped;
        try { mapped = ClientToScreen(hwnd, ref a) && ClientToScreen(hwnd, ref b); }
        finally { SetThreadDpiAwarenessContext(previous); }
        if (!mapped || !LogicalToPhysicalPointForPerMonitorDPI(hwnd, ref a) || !LogicalToPhysicalPointForPerMonitorDPI(hwnd, ref b))
            return null;
        return new RECT
        {
            Left = Math.Min(a.X, b.X),
            Top = Math.Min(a.Y, b.Y),
            Right = Math.Max(Math.Max(a.X, b.X), Math.Min(a.X, b.X) + 1),
            Bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Min(a.Y, b.Y) + 1),
        };
    }

    /// <summary>The meter's spot and size on this taskbar (pixels, relative to the taskbar), and whether it fits.</summary>
    private (int X, int W, int H, int MaxOffset, bool Fits) OnTaskbar(TaskbarInfo t)
    {
        _scale = t.Scale;
        var fontPx = t.Bounds.Height / _scale < 36 ? 11f : 12f; // Windows 10's small taskbar buttons
        var content = Painter(_scale, fontPx).Measure(_s);
        _pad = (int)MathF.Round(8 * _scale);
        var w = (int)content.Width + 2 * _pad;
        var notifyLeft = t.Notify.Width > 0 ? t.Notify.Left - t.Bounds.Left : 0;
        var offset = _dragging ? _offsetPx : (int)MathF.Round(_s.Offset * _scale);
        var (x, max, fits) = MeterGeometry.InTaskbar(t.Bounds.Width, notifyLeft, t.ButtonsRight, w, offset,
            gap: (int)MathF.Round(4 * _scale), fallbackRight: (int)MathF.Round(200 * _scale));
        return (x, w, t.Bounds.Height, max, fits);
    }

    private MeterPainter Painter(float scale, float fontPx)
    {
        if (_painter is null || _painterKey != (scale, fontPx))
        {
            _painter?.Dispose();
            _painter = new MeterPainter(scale, fontPx);
            _painterKey = (scale, fontPx);
        }
        return _painter;
    }

    // ── Drawing ──

    private void Paint()
    {
        if (_meter == IntPtr.Zero || _painter is null || _hidden || _placed.X == int.MinValue) return;
        if (_desktop)
        {
            PaintDesktop();
            return;
        }
        var (_, _, w, h) = _placed;
        var painter = _painter;
        var embedded = _embedded;
        var shown = _meterSurface.Present(_meter, w, h, g =>
        {
            if (embedded)
            {
                // Alpha 1: invisible, but it makes the whole rectangle take the mouse (fully clear pixels let clicks through).
                using (var hit = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) g.FillRectangle(hit, 0, 0, w, h);
                if (_hover || _dragging)
                {
                    var inset = 4 * _scale;
                    using var hover = new SolidBrush(_theme.Hover);
                    MeterPainter.FillRounded(g, hover, new RectangleF(1, inset, w - 2, h - 2 * inset), 4 * _scale);
                }
            }
            else
            {
                var box = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                using (var bg = new SolidBrush(_theme.PillBg)) MeterPainter.FillRounded(g, bg, box, 7 * _scale);
                using (var line = new Pen(_moving ? MoveOutline : _theme.PillLine, _moving ? 2 * _scale : 1))
                    MeterPainter.DrawRounded(g, line, box, 7 * _scale);
            }
            painter.Draw(g, _s, _reading, _pad, 0, h, _theme);
        });
        if (!shown && embedded && _parent != IntPtr.Zero)
        {
            // A layered child window needs Windows 8 or later and the app manifest saying so (app.manifest).
            AttachFailed(_parent, $"layered child window refused, error {Marshal.GetLastWin32Error()}");
            DestroyMeter();
            Place();
            Paint();
        }
    }

    /// <summary>
    /// On the desktop the meter paints itself (WM_PAINT) and is see-through as a whole. Since Windows 11 24H2 the
    /// desktop draws a child window's per-pixel picture (UpdateLayeredWindow) not at all, but a layered child with one
    /// opacity for the whole window as usual; the rounded corners come from the window's region instead.
    /// </summary>
    private void PaintDesktop()
    {
        var (_, _, w, h) = _placed;
        if (_desktopFrame is null || _desktopFrame.Width != w || _desktopFrame.Height != h)
        {
            _desktopFrame?.Dispose();
            _desktopFrame = MeterPainter.NewBitmap(w, h);
        }
        using (var g = MeterPainter.Prepare(_desktopFrame))
        {
            var bg = _theme.PillBg;
            g.Clear(Color.FromArgb(255, bg.R, bg.G, bg.B));
            _painter!.Draw(g, _s, _reading, _pad, 0, h, _theme);
        }
        if (!SetLayeredWindowAttributes(_meter, 0, _theme.PillBg.A, LWA_ALPHA))
        {
            DesktopFailed($"layered child window refused, error {Marshal.GetLastWin32Error()}");
            DestroyMeter();
            Place();
            Paint();
            return;
        }
        InvalidateRect(_meter, IntPtr.Zero, false);
    }

    private void PaintFromFrame()
    {
        var dc = BeginPaint(_meter, out var ps);
        try
        {
            if (dc != IntPtr.Zero && _desktopFrame is { } frame)
            {
                using var g = Graphics.FromHdc(dc);
                g.DrawImageUnscaled(frame, 0, 0);
            }
        }
        finally { EndPaint(_meter, ref ps); }
    }

    // ── The hover card ──

    private void ShowCard()
    {
        if (_meter == IntPtr.Zero || !_embedded || _taskbar is null || _painter is null) return;
        if (_card == IntPtr.Zero)
            _card = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                CardClass, null, WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_card == IntPtr.Zero) return;
        _cardShown = true;
        PaintCard();
    }

    private void PaintCard()
    {
        if (_card == IntPtr.Zero || _painter is null || _taskbar is not { } t) return;
        var rows = MeterFormat.Details(_s, _reading);
        var title = L.TmCardTitle;
        var hint = L.TmCardHint;
        var size = _painter.MeasureCard(rows, title, hint);
        var w = (int)size.Width;
        var h = (int)size.Height;
        var monitor = TaskbarProbe.MonitorOf(_meter);
        var (x, y) = MeterGeometry.Card(_rect.Left, _rect.Right, t.Bounds.Top, t.Bounds.Bottom, t.AtTop,
            monitor.Left, monitor.Right, w, h, (int)MathF.Round(8 * _scale));
        SetWindowPos(_card, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        var painter = _painter;
        _cardSurface.Present(_card, w, h, g => painter.DrawCard(g, rows, title, hint, _theme, size));
    }

    private void HideCard()
    {
        if (_cardShown && _card != IntPtr.Zero) ShowWindow(_card, SW_HIDE);
        _cardShown = false;
    }

    // ── Mouse ──

    private void OnMouseMove()
    {
        if (_moving)
        {
            if (_down && GetCursorPos(out var at)) MoveTo(at.X - _grab.X, at.Y - _grab.Y);
            return;
        }
        if (!_tracking)
        {
            var tme = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = _meter };
            _tracking = TrackMouseEvent(ref tme);
        }
        if (!_hover)
        {
            _hover = true;
            Paint();
            if (!_down) SetTimer(_host, CardTimer, CardDelayMs, IntPtr.Zero);
        }
        if (!_down) return;
        GetCursorPos(out var p);
        var dx = p.X - _downX;
        if (!_dragging && Math.Abs(dx) >= Math.Max(4, GetSystemMetrics(SM_CXDRAG)))
        {
            _dragging = true;
            KillTimer(_host, CardTimer);
            HideCard();
            SetCursor(LoadCursorW(IntPtr.Zero, IDC_SIZEWE));
        }
        if (_dragging)
        {
            // Dragging left moves the meter away from the notification area: a larger offset.
            _offsetPx = Math.Clamp(_dragStartOffset - dx, 0, _maxOffset);
            Position();
            Paint();
        }
    }

    private void OnDown()
    {
        if (_moving)
        {
            if (!GetCursorPos(out var at)) return;
            SetForegroundWindow(_meter);
            _down = true;
            _grab = (at.X - _placed.X, at.Y - _placed.Y);
            _moveTouchedAt = Stopwatch.GetTimestamp();
            SetCapture(_meter);
            SetTimer(_host, DragTimer, DragMs, IntPtr.Zero);
            return;
        }
        if (!_embedded) return;
        GetCursorPos(out var p);
        _down = true;
        _downX = p.X;
        _dragStartOffset = _offsetPx;
        KillTimer(_host, CardTimer);
        HideCard();
        SetCapture(_meter);
    }

    private void OnUp()
    {
        if (_moving)
        {
            if (!_down) return;
            _down = false;
            ReleaseCapture();
            EndMove(save: true);
            return;
        }
        if (!_down) return;
        EndPress(click: true);
    }

    private void EndPress(bool click)
    {
        var dragged = _dragging;
        _down = false;
        _dragging = false;
        ReleaseCapture(); // raises WM_CAPTURECHANGED, which sees _down already false
        if (dragged)
        {
            var dip = (int)MathF.Round(_offsetPx / _scale);
            MeterPrefs.Update(s => s with { Offset = dip });
        }
        else if (click)
        {
            TaskbarMeterHost.OnUi(TaskbarMeterHost.OpenThisPc);
        }
        Paint();
    }

    // ── Moving the desktop meter ──

    private void StartMove()
    {
        if (_moving || !_s.Shown || _s.Placement != MeterPlacement.Desktop || _meter == IntPtr.Zero || _placed.X == int.MinValue) return;
        var (x, y, w, h) = (_rect.Left, _rect.Top, _rect.Width, _rect.Height);
        DestroyMeter();
        // An ordinary top-most window for the drag: it takes the mouse (no WS_EX_TRANSPARENT), the desktop can't, and it
        // may become the foreground window (no WS_EX_NOACTIVATE) so it keeps the mouse while dragged fast.
        _meter = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            MeterClass, null, WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_meter == IntPtr.Zero)
        {
            Place();
            Paint();
            return;
        }
        _moving = true;
        _moveFrom = (x, y);
        _moveDpi = TaskbarProbe.Screen(_screen).Dpi;
        _moveTouchedAt = Stopwatch.GetTimestamp();
        SetWindowPos(_meter, HWND_TOPMOST, x, y, w, h, SWP_SHOWWINDOW);
        // Allowed: the tray (this process) is in front, its Settings button was just clicked. Refused, the keys don't
        // reach it until it is clicked; dragging still works (DragTick).
        if (!SetForegroundWindow(_meter))
            TrayLog.Warn("Meter", "Windows kept another window in front while the meter is being moved; click the meter to use the keys.");
        _placed = (x, y, w, h);
        Paint();
        ShowMoveHint();
    }

    /// <summary>
    /// Follows the pointer while the button is down (#177). Windows sends the mouse to a window that holds it only while
    /// that window is in front; should another one be, a fast drag would leave the meter behind.
    /// </summary>
    private void DragTick()
    {
        if (!_moving || !_down)
        {
            KillTimer(_host, DragTimer);
            return;
        }
        if (!ButtonHeld())
        {
            OnUp();
            return;
        }
        if (GetCursorPos(out var at)) MoveTo(at.X - _grab.X, at.Y - _grab.Y);
    }

    private void MoveTo(int x, int y)
    {
        var (oldX, oldY, w, h) = _placed;
        if ((x, y) == (oldX, oldY)) return;
        _placed = (x, y, w, h);
        _moveTouchedAt = Stopwatch.GetTimestamp();
        SetWindowPos(_meter, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        ShowMoveHint();
    }

    /// <summary>Moving by keyboard (#177): arrows (a pixel at a time with Shift), Enter to put it down, Esc to leave it.</summary>
    private void OnMoveKey(int key)
    {
        if (key == VK_ESCAPE)
        {
            CancelMove();
            return;
        }
        if (_down) return; // the mouse has it
        if (key == VK_RETURN)
        {
            EndMove(save: true);
            return;
        }
        var step = GetKeyState(VK_SHIFT) < 0 ? 1 : Math.Max(1, (int)MathF.Round(NudgeStep * _scale));
        var (dx, dy) = key switch
        {
            VK_LEFT => (-step, 0),
            VK_RIGHT => (step, 0),
            VK_UP => (0, -step),
            VK_DOWN => (0, step),
            _ => (0, 0),
        };
        if ((dx, dy) == (0, 0)) return;
        var (x, y, w, h) = _placed;
        // Its middle stays on some monitor, so it can't be lost off screen but can cross to the next one.
        if (TaskbarProbe.OnAnyScreen(x + dx + w / 2, y + dy + h / 2)) MoveTo(x + dx, y + dy);
    }

    /// <summary>What to do with the lifted meter, on a card that follows it.</summary>
    private void ShowMoveHint()
    {
        if (_painter is null) return;
        if (_card == IntPtr.Zero)
            _card = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                CardClass, null, WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_card == IntPtr.Zero) return;
        var painter = _painter;
        var (title, hint) = (L.TmMoveCardTitle, L.TmMoveCardHint);
        var size = painter.MeasureCard([], title, hint);
        var (w, h) = ((int)size.Width, (int)size.Height);
        var (mx, my, mw, mh) = _placed;
        var meter = new RECT { Left = mx, Top = my, Right = mx + mw, Bottom = my + mh };
        var (x, y) = MeterGeometry.MoveHint(meter, TaskbarProbe.ScreenAt(mx + mw / 2, my + mh / 2).Work, w, h, (int)MathF.Round(8 * _scale));
        SetWindowPos(_card, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (_cardShown) return; // only follows; its picture stays
        _cardShown = true;
        _cardSurface.Present(_card, w, h, g => painter.DrawCard(g, [], title, hint, _theme, size));
    }

    private void CancelMove()
    {
        if (_down)
        {
            _down = false; // first, or the WM_CAPTURECHANGED this raises would take it as a drop
            ReleaseCapture();
        }
        EndMove(save: false);
    }

    private static bool ButtonHeld() =>
        GetAsyncKeyState(GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON) < 0;

    /// <summary>Back onto the desktop: where it was dropped (<paramref name="save"/>), or where it was before.</summary>
    private void EndMove(bool save, bool place = true)
    {
        var (x, y, w, h) = _placed;
        _moving = false;
        _down = false;
        KillTimer(_host, DragTimer);
        DestroyMeter();
        // A click without a drag changes nothing (and doesn't pin the spot to this monitor's name).
        if (save && (x, y) != _moveFrom)
        {
            // Saved against the monitor under the meter's middle, as a share of the room it has there — measured at that
            // monitor's scale, as PlaceOnDesktop will read it back.
            var (work, dpi, device) = TaskbarProbe.ScreenAt(x + w / 2, y + h / 2);
            var (dw, dh) = DesktopSize(dpi);
            var margin = (int)MathF.Round(DesktopMargin * dpi / 96f);
            var (fx, fy) = MeterGeometry.DesktopFractions(work, dw, dh, margin, x, y);
            MeterPrefs.Update(v => v with { DesktopScreen = device, DesktopX = fx, DesktopY = fy, DesktopMonitorId = TaskbarProbe.MonitorId(device) });
            _s = MeterPrefs.Current;
            _screenKnown = false;
        }
        if (!place) return;
        Place();
        Paint();
    }

    // ── The right-click menu ──

    private const int CmdOpen = 1, CmdCpu = 10, CmdMemory = 11, CmdDisk = 12, CmdGpu = 13, CmdNetwork = 14,
        CmdTwoLines = 20, CmdOneLine = 21, CmdBars = 22, CmdOnTaskbar = 30, CmdAboveClock = 31, CmdOnDesktop = 32, CmdReset = 40,
        CmdSettings = 50, CmdHide = 60;

    private void ShowMenu(IntPtr at)
    {
        KillTimer(_host, CardTimer);
        HideCard();
        int x = LoWord(at), y = HiWord(at);
        if ((long)at == -1 && GetCursorPos(out var p)) (x, y) = (p.X, p.Y);

        var s = _s;
        var count = (s.Cpu ? 1 : 0) + (s.Memory ? 1 : 0) + (s.Disk ? 1 : 0) + (s.Gpu ? 1 : 0) + (s.Network ? 1 : 0);
        uint Check(bool on) => on ? MF_CHECKED | (count == 1 ? MF_GRAYED : 0) : 0; // the last item shown can't go
        uint Mark(bool on) => on ? MF_CHECKED : 0;

        var items = CreatePopupMenu();
        AppendMenuW(items, Check(s.Cpu), CmdCpu, "CPU");
        AppendMenuW(items, Check(s.Memory), CmdMemory, L.TmMemory);
        AppendMenuW(items, Check(s.Disk), CmdDisk, L.TmDisk);
        AppendMenuW(items, Check(s.Gpu), CmdGpu, "GPU");
        AppendMenuW(items, Check(s.Network), CmdNetwork, L.TmNetwork);

        var shapes = CreatePopupMenu();
        AppendMenuW(shapes, Mark(s.Shape == MeterShape.TwoLines), CmdTwoLines, L.TmShapeTwo);
        AppendMenuW(shapes, Mark(s.Shape == MeterShape.OneLine), CmdOneLine, L.TmShapeOne);
        AppendMenuW(shapes, Mark(s.Shape == MeterShape.Bars), CmdBars, L.TmShapeBars);

        var places = CreatePopupMenu();
        AppendMenuW(places, Mark(s.Placement == MeterPlacement.Taskbar), CmdOnTaskbar, L.TmPlaceTaskbar);
        AppendMenuW(places, Mark(s.Placement == MeterPlacement.AboveClock), CmdAboveClock, L.TmPlaceClock);
        AppendMenuW(places, Mark(s.Placement == MeterPlacement.Desktop), CmdOnDesktop, L.TmPlaceDesktop);

        var menu = CreatePopupMenu();
        AppendMenuW(menu, MF_STRING, CmdOpen, L.TmMenuOpen);
        SetMenuDefaultItem(menu, CmdOpen, 0);
        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(menu, MF_POPUP, items, L.TmItems);
        AppendMenuW(menu, MF_POPUP, shapes, L.TmShape);
        AppendMenuW(menu, MF_POPUP, places, L.TmPlacement);
        AppendMenuW(menu, s.Offset == 0 ? MF_GRAYED : MF_STRING, CmdReset, L.TmResetPosition);
        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING, CmdSettings, L.TmMenuSettings);
        AppendMenuW(menu, MF_STRING, CmdHide, L.TmMenuHide);

        // The menu closes on a click elsewhere only when its owner is the foreground window.
        SetForegroundWindow(_host);
        var cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_BOTTOMALIGN, x, y, _host, IntPtr.Zero);
        PostMessageW(_host, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu); // and its submenus

        switch (cmd)
        {
            case CmdOpen: TaskbarMeterHost.OnUi(TaskbarMeterHost.OpenThisPc); break;
            case CmdCpu: MeterPrefs.Update(v => v with { Cpu = !v.Cpu }); break;
            case CmdMemory: MeterPrefs.Update(v => v with { Memory = !v.Memory }); break;
            case CmdDisk: MeterPrefs.Update(v => v with { Disk = !v.Disk }); break;
            case CmdGpu: MeterPrefs.Update(v => v with { Gpu = !v.Gpu }); break;
            case CmdNetwork: MeterPrefs.Update(v => v with { Network = !v.Network }); break;
            case CmdTwoLines: MeterPrefs.Update(v => v with { Shape = MeterShape.TwoLines }); break;
            case CmdOneLine: MeterPrefs.Update(v => v with { Shape = MeterShape.OneLine }); break;
            case CmdBars: MeterPrefs.Update(v => v with { Shape = MeterShape.Bars }); break;
            case CmdOnTaskbar: MeterPrefs.Update(v => v with { Placement = MeterPlacement.Taskbar }); break;
            case CmdAboveClock: MeterPrefs.Update(v => v with { Placement = MeterPlacement.AboveClock }); break;
            case CmdOnDesktop: MeterPrefs.Update(v => v with { Placement = MeterPlacement.Desktop }); break;
            case CmdReset: MeterPrefs.Update(v => v with { Offset = 0 }); break;
            case CmdSettings: TaskbarMeterHost.OnUi(TaskbarMeterHost.OpenSettings); break;
            case CmdHide: MeterPrefs.Update(v => v with { Enabled = false }); break;
        }
    }

    // ── Teardown ──

    private void DestroyMeter()
    {
        HideCard();
        WatchHover(false);
        _hover = _tracking = _down = _dragging = false;
        _placed = (int.MinValue, 0, 0, 0);
        if (_meter == IntPtr.Zero) return;
        var meter = _meter;
        _meter = IntPtr.Zero;
        _embedded = _desktop = false;
        _parent = IntPtr.Zero;
        _regionSize = default;
        DestroyWindow(meter);
    }

    private void Teardown()
    {
        if (_host != IntPtr.Zero)
        {
            KillTimer(_host, TickTimer);
            KillTimer(_host, CardTimer);
            KillTimer(_host, DragTimer);
        }
        DestroyMeter(); // and the hover timer
        if (_card != IntPtr.Zero)
        {
            DestroyWindow(_card);
            _card = IntPtr.Zero;
        }
        _cardShown = false;
        if (_host != IntPtr.Zero)
        {
            var host = _host;
            _host = IntPtr.Zero;
            DestroyWindow(host);
        }
    }

    private void SetState(MeterState state)
    {
        if (state == _state) return;
        _state = state;
        _stateChanged(this, state);
    }
}
