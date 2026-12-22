using System.IO;
using Microsoft.Win32;
using static LocalOpsBot.Tray.TaskbarMeter.MeterNative;

namespace LocalOpsBot.Tray.TaskbarMeter;

/// <summary>
/// The primary taskbar as the meter sees it, in physical pixels (the meter's thread is per-monitor aware).
/// <see cref="ButtonsRight"/>: where the app buttons end, relative to the taskbar; 0 when unknown.
/// </summary>
internal readonly record struct TaskbarInfo(IntPtr Handle, RECT Bounds, RECT Notify, uint Edge, uint Dpi, int ButtonsRight)
{
    public bool Horizontal => Edge is ABE_TOP or ABE_BOTTOM;
    public bool AtTop => Edge == ABE_TOP;
    public float Scale => Dpi / 96f;
}

/// <summary>
/// Reads where the taskbar and its notification area are, and the few Windows settings the meter follows. Windows has
/// no API for adding to the taskbar, so this goes by the taskbar's own windows: <c>Shell_TrayWnd</c> and its child
/// <c>TrayNotifyWnd</c>, which Windows 10 and 11 both still have (DECISIONS M-83).
/// </summary>
internal static class TaskbarProbe
{
    public static TaskbarInfo? Find()
    {
        var taskbar = FindWindowW("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out var bounds) || bounds.Width <= 0 || bounds.Height <= 0) return null;

        var notify = default(RECT);
        var tray = FindWindowExW(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var r) && r.Width > 0) notify = r;

        var data = new APPBARDATA { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = taskbar };
        var edge = SHAppBarMessage(ABM_GETTASKBARPOS, ref data) != IntPtr.Zero ? data.uEdge : EdgeOf(bounds);

        uint dpi = 96;
        try { dpi = GetDpiForWindow(taskbar); }
        catch (EntryPointNotFoundException) { /* Windows 10 before 1607 */ }

        // Windows 11's taskbar (drawn in XAML) centres its buttons unless set to the left; its "Start" window still
        // marks where the group begins.
        var buttonsRight = 0;
        var start = FindWindowExW(taskbar, IntPtr.Zero, "Start", null);
        if (start != IntPtr.Zero && GetWindowRect(start, out var s) && s.Width > 0
            && FindWindowExW(taskbar, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null) != IntPtr.Zero)
            buttonsRight = MeterGeometry.CentredButtonsRight(bounds.Width, s.Left - bounds.Left, ButtonsCentred());
        return new TaskbarInfo(taskbar, bounds, notify, edge, dpi == 0 ? 96 : dpi, buttonsRight);
    }

    /// <summary>Settings › Personalization › Taskbar › "Taskbar alignment": centre unless set to the left (0).</summary>
    private static bool ButtonsCentred()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("TaskbarAl") is not int al || al != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    /// <summary>Which screen edge the taskbar is on when Windows won't say: the long side tells horizontal from vertical.</summary>
    private static uint EdgeOf(RECT r) => r.Width >= r.Height ? ABE_BOTTOM : ABE_LEFT;

    /// <summary>Whether the taskbar uses the light theme (Settings › Personalization › Colors › "Windows mode").</summary>
    public static bool LightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// A full-screen app, game or presentation has the primary screen (where the floating meter is): the meter steps
    /// aside. Windows' own "busy" (QUNS_BUSY) is not enough by itself: a Remote Desktop session reports it with no
    /// full-screen window anywhere (seen 2026-12-03), which hid the meter for good. So it counts only when the
    /// foreground window really covers the primary monitor.
    /// </summary>
    public static bool FullScreenBusy()
    {
        int state;
        try
        {
            if (SHQueryUserNotificationState(out state) != 0) return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        // QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE: no doubt about those.
        if (state is 3 or 4) return true;
        if (state != 2) return false; // QUNS_BUSY

        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !GetWindowRect(window, out var rect)) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        var (_, monitor, _) = PrimaryWork();
        return MeterGeometry.CoversScreen(name.ToString(), rect, monitor);
    }

    /// <summary>The primary monitor's work area (the screen less the taskbar) and its DPI.</summary>
    public static (RECT Work, RECT Monitor, uint Dpi) PrimaryWork()
    {
        var monitor = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info))
        {
            var work = default(RECT);
            SystemParametersInfoW(SPI_GETWORKAREA, 0, ref work, 0);
            info.rcWork = info.rcMonitor = work;
        }
        uint dpi = 96;
        try { if (GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out var x, out _) == 0) dpi = x; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return (info.rcWork, info.rcMonitor, dpi);
    }

    /// <summary>
    /// Where the desktop's wallpaper is drawn, under the icons: the window to make the meter a child of and the sibling
    /// to put it just below (<see cref="HWND_TOP"/> = top of its parent). Null when not found. Undocumented, like the
    /// taskbar: <c>0x052C</c> to <c>Progman</c> makes Explorer split the wallpaper off into a <c>WorkerW</c>, as
    /// wallpaper apps have done since Windows 7. Windows 11 24H2 keeps that <c>WorkerW</c> and the icons'
    /// <c>SHELLDLL_DefView</c> both inside <c>Progman</c>; before it the <c>WorkerW</c> is the top-level window after
    /// the one holding the icons. The message goes only when the split isn't there yet, and from another thread (#175): a
    /// busy Explorer can take a second over it, so past <see cref="SplitWaitMs"/> <c>Pending</c> is true: ask again soon.
    /// Call it from one thread only.
    /// </summary>
    public static ((IntPtr Parent, IntPtr After)? Layer, bool Pending) WallpaperLayer()
    {
        var progman = FindWindowW("Progman", null);
        if (progman == IntPtr.Zero) return (null, false);
        if (FindWallpaper(progman) is { } layer && layer.Parent != progman && IsWindowVisible(layer.Parent)) return (layer, false);
        _split ??= Task.Run(() => SendMessageTimeoutW(progman, 0x052C, 0xD, 1, SMTO_ABORTIFHUNG, 1000, out _));
        if (!_split.Wait(SplitWaitMs)) return (null, true);
        _split = null;
        return (FindWallpaper(progman), false);
    }

    /// <summary>An Explorer that isn't busy answers within a few milliseconds.</summary>
    private const int SplitWaitMs = 100;
    private static Task? _split;

    private static (IntPtr Parent, IntPtr After)? FindWallpaper(IntPtr progman)
    {
        var icons = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (icons != IntPtr.Zero)
        {
            var inside = FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);
            return inside != IntPtr.Zero ? (inside, HWND_TOP) : (progman, icons);
        }
        for (var w = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "WorkerW", null); w != IntPtr.Zero; w = FindWindowExW(IntPtr.Zero, w, "WorkerW", null))
        {
            if (FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) continue;
            var wallpaper = FindWindowExW(IntPtr.Zero, w, "WorkerW", null);
            return wallpaper != IntPtr.Zero ? (wallpaper, HWND_TOP) : null;
        }
        return null;
    }

    /// <summary>
    /// The monitor called <paramref name="device"/> (e.g. <c>\\.\DISPLAY2</c>): its work area, DPI and name; the
    /// primary monitor's when it is null or no longer attached.
    /// </summary>
    public static (RECT Work, uint Dpi, string? Device) Screen(string? device)
    {
        if (device is not null)
        {
            var found = IntPtr.Zero;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref RECT _, IntPtr _) =>
            {
                if (DeviceOf(m) != device) return true;
                found = m;
                return false;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero) return Describe(found);
        }
        var primary = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
        var (work, _, dpi) = PrimaryWork();
        return (work, dpi, DeviceOf(primary));
    }

    /// <summary>The monitor nearest a point in screen pixels: its work area, DPI and name.</summary>
    public static (RECT Work, uint Dpi, string? Device) ScreenAt(int x, int y) =>
        Describe(MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST));

    private static (RECT Work, uint Dpi, string? Device) Describe(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfoExW(monitor, ref info)) return (PrimaryWork().Work, PrimaryWork().Dpi, null);
        uint dpi = 96;
        try { if (GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out var x, out _) == 0) dpi = x; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return (info.rcWork, dpi, string.IsNullOrEmpty(info.szDevice) ? null : info.szDevice);
    }

    /// <summary>
    /// The device name to put the desktop meter on now: the monitor saved as <paramref name="monitorId"/> under whatever
    /// name it has today, null (the primary one) when it isn't attached; without an id, <paramref name="device"/> as saved.
    /// </summary>
    public static string? ResolveScreen(string? monitorId, string? device)
    {
        if (monitorId is null) return device;
        var attached = new List<(string Device, string? Id)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref RECT _, IntPtr _) =>
        {
            if (DeviceOf(m) is { } name) attached.Add((name, MonitorId(name)));
            return true;
        }, IntPtr.Zero);
        return PickScreen(monitorId, attached);
    }

    internal static string? PickScreen(string monitorId, IReadOnlyList<(string Device, string? Id)> attached)
    {
        foreach (var (device, id) in attached)
            if (string.Equals(id, monitorId, StringComparison.OrdinalIgnoreCase)) return device;
        return null;
    }

    /// <summary>
    /// The monitor behind a device name, as Windows' own path for it (its model and the port it is on, e.g.
    /// <c>\\?\DISPLAY#GSM5B09#…</c>); null when Windows doesn't say (a remote session).
    /// </summary>
    public static string? MonitorId(string? device)
    {
        if (device is null) return null;
        var info = new DISPLAY_DEVICE { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAY_DEVICE>() };
        return EnumDisplayDevicesW(device, 0, ref info, EDD_GET_DEVICE_INTERFACE_NAME) && !string.IsNullOrEmpty(info.DeviceID)
            ? info.DeviceID : null;
    }

    /// <summary>Whether a point in screen pixels is on any monitor.</summary>
    public static bool OnAnyScreen(int x, int y) => MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONULL) != IntPtr.Zero;

    private static string? DeviceOf(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfoExW(monitor, ref info) && !string.IsNullOrEmpty(info.szDevice) ? info.szDevice : null;
    }

    /// <summary>The monitor a window is on (the hover card stays inside it).</summary>
    public static RECT MonitorOf(IntPtr hwnd)
    {
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info);
        return info.rcMonitor;
    }
}
