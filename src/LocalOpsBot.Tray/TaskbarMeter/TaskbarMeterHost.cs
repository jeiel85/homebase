using System.Windows.Threading;

namespace LocalOpsBot.Tray.TaskbarMeter;

/// <summary>
/// Starts and stops the taskbar meter (DECISIONS M-83) as its settings say. Called on the WPF thread at start-up and
/// exit; <see cref="MeterPrefs.Changed"/> can come from any thread, the meter's own included (its menu).
/// </summary>
internal static class TaskbarMeterHost
{
    private static readonly object Gate = new();
    private static MeterRunner? _runner;
    private static Dispatcher? _ui;
    private static bool _started;
    private static MeterState _state;

    /// <summary>Opens Homebase on this PC's page; run on the WPF thread.</summary>
    internal static Action? OpenThisPc { get; set; }

    /// <summary>Opens Settings › Taskbar; run on the WPF thread.</summary>
    internal static Action? OpenSettings { get; set; }

    /// <summary>Where the meter is now; <see cref="StateChanged"/> fires (on any thread) when that changes.</summary>
    public static MeterState State
    {
        get { lock (Gate) return _state; }
    }

    public static event Action? StateChanged;

    public static void Start()
    {
        _ui = Dispatcher.CurrentDispatcher;
        lock (Gate)
        {
            if (_started) return;
            _started = true;
        }
        MeterPrefs.Changed += Apply;
        Apply();
    }

    public static void Stop()
    {
        MeterPrefs.Changed -= Apply;
        MeterRunner? runner;
        lock (Gate)
        {
            _started = false;
            runner = _runner;
            _runner = null;
        }
        Halt(runner);
    }

    private static void Apply()
    {
        MeterRunner? stop = null;
        lock (Gate)
        {
            if (!_started) return;
            if (MeterPrefs.Current.Shown)
            {
                if (_runner is null)
                {
                    _runner = new MeterRunner(OnState);
                    _runner.Start();
                }
                else _runner.Reapply();
            }
            else
            {
                stop = _runner;
                _runner = null;
            }
        }
        Halt(stop);
    }

    /// <summary>Lifts the desktop meter for dragging; nothing when the meter isn't running.</summary>
    public static void BeginMove()
    {
        lock (Gate) _runner?.BeginMove();
    }

    private static void Halt(MeterRunner? runner)
    {
        if (runner is null) return;
        runner.RequestStop();
        // Turned off from the meter's own menu: that thread is ending by itself and can't wait for itself.
        if (Thread.CurrentThread != runner.Thread && !runner.Join(TimeSpan.FromSeconds(2)))
            Services.TrayLog.Warn("Meter", "The taskbar meter did not stop within 2 s.");
    }

    private static void OnState(MeterRunner runner, MeterState state)
    {
        lock (Gate)
        {
            // A runner that was replaced reports its end after the new one has started: that is old news.
            if (runner != _runner && !(state.Mode == MeterMode.Off && _runner is null)) return;
            if (state == _state) return;
            _state = state;
        }
        StateChanged?.Invoke();
    }

    /// <summary>Runs <paramref name="action"/> on the WPF thread, without waiting (the meter's thread never blocks).</summary>
    internal static void OnUi(Action? action)
    {
        if (action is not null) _ui?.BeginInvoke(action);
    }
}
