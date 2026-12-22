using System.IO;
using System.ServiceProcess;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Core.Monitoring;
using LocalOpsBot.Infrastructure.Windows;
using LocalOpsBot.Tray.Dashboard;
using LocalOpsBot.Tray.Services;
using LocalOpsBot.Tray.Services.Mobile;
using static LocalOpsBot.Tray.Dashboard.Hb;

namespace LocalOpsBot.Tray;

/// <summary>The Homebase window's pages, picked in its masthead (DECISIONS M-49).</summary>
public enum DashTab { Devices, Notifications, Settings }

/// <summary>
/// The Homebase window, opened from the tray. Three pages picked in the masthead (DECISIONS M-49):
/// <list type="bullet">
/// <item>Devices, a device hub (M-46): every device on the left — this PC, the PCs linked either way,
/// the phones — and the selected one on the right at the level the phone app shows a PC. PCs are live
/// (this PC from the Agent's own sampler, a linked PC over its live view); phones show their last
/// report. Read-only by design, but for the names: a device can be given an alias for the whole
/// group (M-50, M-51) from the pencil beside its name, F2, or its tile's right-click menu.</item>
/// <item>The notification center (<see cref="NotificationCenterPanel"/>, M-32).</item>
/// <item>Settings (<see cref="SettingsPanel"/>).</item>
/// </list>
/// Nothing is collected while a page is out of view: the Agent closes a live view nobody asked about
/// for 10 s, and the other pages read only when they come into view.
/// </summary>
public partial class DashboardWindow : ThemedWindow
{
    private const string ServiceName = "Homebase.Agent";

    private readonly IDashboardSource _source;
    private readonly bool _preview;
    private readonly ISystemMetricsCollector _metrics = new WindowsSystemMetricsCollector();
    private readonly IDiskCollector _disk = new WindowsDiskCollector();
    private readonly INetworkStatusChecker _network = new WindowsNetworkStatusChecker();
    private readonly ConnectionReadiness _readiness = new();
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, History> _histories = new(StringComparer.Ordinal);
    private IReadOnlyList<DeviceItem> _items = Array.Empty<DeviceItem>();
    private DeviceOverview? _overview;
    private string _selected = DeviceList.SelfKey;
    private PcLiveView? _live;
    private string? _liveKey;
    private string? _shownKey;
    private bool _refreshing;
    /// <summary>The list's refresh (M-59) is waiting for the Agent.</summary>
    private bool _reconnecting;
    /// <summary>Read the device list on the next tick, whatever the count (after a refresh).</summary>
    private bool _reread;
    private int _ticks;
    private Connections? _connections;
    private DashTab _tab = DashTab.Devices;

    internal DashboardWindow(UpdateCoordinator updates) : this(new BridgeDashboardSource(), preview: false, updates) { }

    internal DashboardWindow(IDashboardSource source, bool preview, UpdateCoordinator updates)
    {
        _source = source;
        _preview = preview;
        InitializeComponent();
        SettingsView.Attach(updates);
        if (!preview)
        {
            DashboardPrefs.Load(this, out var selected);
            if (selected is not null) _selected = selected;
        }

        ShowUnread(NotificationCenter.Unread);
        Action<int> onUnread = ShowUnread;
        NotificationCenter.UnreadChanged += onUnread;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        _toastHide.Tick += (_, _) => SlideToast(show: false);

        // Refresh at once whenever the window is shown again and stop asking for live views while it
        // is hidden. Hiding is what closing the old Settings window was: unsaved input there is dropped.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { _ticks = 0; Refresh(); _timer.Start(); }
            // A prewarm's hide keeps the saved size: the window was never where the user put it.
            else { _timer.Stop(); if (!_preview && !_prewarming) DashboardPrefs.Save(this, _selected); }
            SyncPages();
            if (!IsVisible) { SettingsView.Discard(); HideToastNow(); }
        };
        // Minimized is out of view too: the Settings page stops polling the Agent (M-13), and a send's outcome comes as a
        // balloon instead of waiting in a message nobody sees (#139).
        StateChanged += (_, _) =>
        {
            SyncPages();
            if (WindowState == WindowState.Minimized) HideToastNow();
        };
        // Files, folders or text dropped on the Devices page (M-66): on a device they go there, elsewhere the user picks.
        AllowDrop = true;
        DragOver += (_, e) => OnDragOver(e, null);
        Drop += (_, e) => OnDrop(e, null);
        // An alias set here, on a phone or on another PC renames the device at once, without waiting for the next poll.
        Action onAliases = () => Dispatcher.BeginInvoke(ApplyAliases);
        DeviceNames.Aliases.Changed += onAliases;
        // Screen control turned on or off in Settings, or a scrcpy window opened or closed (M-91).
        Action onScreen = () => Dispatcher.BeginInvoke(() =>
        {
            _screenEnabled = ScreenControlSettings.Enabled;
            if (_items.Count > 0) RenderScreenControl(Selected());
        });
        ScreenControlSettings.Changed += onScreen;
        ScreenControl.SessionsChanged += onScreen;
        PreviewKeyDown += (_, e) =>
        {
            // F2 renames the selected device and F5 refreshes the list (M-59), on the Devices page only
            // (Settings has text fields of its own).
            if (_tab != DashTab.Devices) return;
            // Ctrl+V sends what is copied to the selected device, or asks where (M-80).
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control
                && !TakesPaste(e.OriginalSource as DependencyObject) && _items.Count > 0)
            {
                e.Handled = true;
                SendClipboard(PasteKey(_items, _selected));
                return;
            }
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                RefreshDevices();
                return;
            }
            if (e.Key != Key.F2 || _items.Count == 0) return;
            e.Handled = true;
            Rename(_selected);
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            NotificationCenter.UnreadChanged -= onUnread;
            DeviceNames.Aliases.Changed -= onAliases;
            ScreenControlSettings.Changed -= onScreen;
            ScreenControl.SessionsChanged -= onScreen;
            CenterView.Stop();
            SettingsView.Stop();
        };
    }

    // ── Pages ──

    /// <summary>The page in front, as the tray needs to know whether a new notification is being looked at.</summary>
    internal bool ShowsNotifications => CenterView.InView;

    /// <summary>The notification center on the clipboard text received or sent (M-70). The window is not shown here.</summary>
    public void ShowClipboardHistory(bool received)
    {
        CenterView.ShowClipboard(received);
        ShowTab(DashTab.Notifications);
    }

    /// <summary>Brings a page to the front (and, for Settings, one of its areas). The window is not shown here.</summary>
    public void ShowTab(DashTab tab, SettingsTab? area = null)
    {
        if (area is { } a) SettingsView.ShowTab(a);
        // Checking the tab raises Nav_Checked, which switches the page.
        (tab switch
        {
            DashTab.Notifications => NavNotifications,
            DashTab.Settings => NavSettings,
            _ => NavDevices,
        }).IsChecked = true;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (CenterView is null) return; // raised while the XAML is still loading
        var tab = ReferenceEquals(sender, NavNotifications) ? DashTab.Notifications
            : ReferenceEquals(sender, NavSettings) ? DashTab.Settings
            : DashTab.Devices;
        if (tab == _tab) return;
        _tab = tab;
        DevicesView.Visibility = tab == DashTab.Devices ? Visibility.Visible : Visibility.Collapsed;
        CenterView.Visibility = tab == DashTab.Notifications ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = tab == DashTab.Settings ? Visibility.Visible : Visibility.Collapsed;
        SyncPages();
        // The send message belongs to the Devices page: it doesn't follow to the others (#139).
        if (tab != DashTab.Devices) HideToastNow();
        // Back on Devices: look again at once (a setting may just have changed), chips included.
        if (tab == DashTab.Devices && IsVisible)
        {
            _ticks = 0;
            Refresh();
        }
    }

    /// <summary>The unread count as the Notifications tab's corner badge (and in its spoken name).</summary>
    private void ShowUnread(int n)
    {
        UnreadText.Text = L.UnreadCount(n);
        UnreadBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(NavNotifications, L.NavNotifications(n));
    }

    /// <summary>Tells the Notifications and Settings pages whether they are in view now.</summary>
    private void SyncPages()
    {
        var shown = IsVisible && WindowState != WindowState.Minimized;
        CenterView.SetInView(shown && _tab == DashTab.Notifications);
        SettingsView.SetInView(shown && _tab == DashTab.Settings);
    }

    private async void Refresh()
    {
        // Ticks re-enter if a request runs long; skip overlapping refreshes (UI thread only, no lock).
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            if (_tab != DashTab.Devices)
            {
                // Another page is in front: keep the service badge current, ask for no device data.
                if (_ticks % 4 == 0)
                    ApplyServiceStatus(_preview ? new ServiceStatusInfo("Running", true, true) : await Task.Run(ReadServiceStatus));
                return;
            }
            if (_ticks % 4 == 0 || _reread)
            {
                _reread = false;
                ApplyServiceStatus(_preview ? new ServiceStatusInfo("Running", true, true) : await Task.Run(ReadServiceStatus));
                var overview = _source.Connected ? await _source.OverviewAsync() : null;
                // A failed answer keeps what is shown; no bridge at all leaves just this PC.
                if (overview is not null || !_source.Connected || _items.Count == 0)
                {
                    _overview = overview;
                    _items = DeviceList.Build(overview, Environment.MachineName, DeviceNames.Aliases);
                    if (_items.All(i => i.Key != _selected)) _selected = DeviceList.SelfKey;
                    RenderRail();
                }
            }
            if (_ticks % 30 == 0 && !_preview)
            {
                var readiness = await Task.Run(_readiness.Probe);
                var forwarding = await Task.Run(SafeForwardingEnabled);
                var autostartOff = await Task.Run(TrayAutostart.IsDisabled);
                var unregistered = forwarding && await Task.Run(TrayConfig.ForwardingNeedsRegistration);
                _connections = new Connections(readiness, forwarding, _source.FeatureEnabled, autostartOff, unregistered);
            }
            else if (_preview && _connections is null)
            {
                _connections = new Connections(new ReadinessSnapshot(AgentServiceState.Running, true, true, 1), true, true, false, false);
            }
            await RenderDetailAsync();
            if (_selected == DeviceList.SelfKey && _ticks % 4 == 0 && _connections is { Phone: true })
            {
                // The range is read, and Threads Archiver looked for, only while the line is in view — the Archiver only when
                // Threads links are in range (M-13, M-78). Both off the UI thread.
                var prefs = await Task.Run(QuickClipSettings.Load);
                _quickPrefs = prefs;
                _archiverRunning = QuickClipRange.CoversThreads(prefs) ? await Task.Run(ArchiverProbe.IsRunning) : null;
            }
            if (_items.FirstOrDefault(i => i.Key == _selected) is { } shown) RenderQuickLine(shown);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A transient failure (bridge dropped mid-request, WMI hiccup): keep what is shown.
            TrayLog.Info("dashboard", $"Refresh failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _ticks++;
            _refreshing = false;
        }
    }

    /// <summary>This PC's page on the Devices tab (a click on the taskbar meter, M-83). The window is not shown here.</summary>
    public void ShowThisPc()
    {
        ShowTab(DashTab.Devices);
        Select(DeviceList.SelfKey);
    }

    /// <summary>Design preview only: open on a given device (<c>--select</c>).</summary>
    internal void PreviewSelect(string key) => _selected = key;

    /// <summary>Design preview only: open the alias dialog for the selected device (<c>--rename</c>).</summary>
    internal void PreviewRename() => Dispatcher.BeginInvoke(() => Rename(_selected), DispatcherPriority.ApplicationIdle);

    /// <summary>Design preview only: show the send message in one of its states (<c>--send-toast</c>, M-80).</summary>
    internal void PreviewToast(string kind)
    {
        var k = Enum.TryParse<SendNoticeKind>(kind, ignoreCase: true, out var parsed) ? parsed : SendNoticeKind.Sent;
        ShowToast(k, k switch
        {
            SendNoticeKind.Working => L.ToastSending("Galaxy S24"),
            SendNoticeKind.Started => L.ToastFilesStarted(2, 3_400_000, "LAPTOP-JEIEL"),
            SendNoticeKind.Failed => "Galaxy Tab S9: " + L.DropNotHere,
            _ => L.ToastTextSent("Galaxy S24", "https://www.threads.com/@homebase/post/…"),
        });
        _toastHide.Stop(); // held for the preview
    }

    private DeviceItem Selected() => _items.FirstOrDefault(i => i.Key == _selected) ?? _items[0];

    // ── Aliases (DECISIONS M-50) ──

    /// <summary>
    /// Asks for the alias of the device <paramref name="key"/> and hands it to the Agent, which shares it
    /// with the group; the table it sends back redraws (through the change event).
    /// </summary>
    private async void Rename(string key)
    {
        if (_items.FirstOrDefault(i => i.Key == key) is not { AliasKey: { } aliasKey } d) return;
        var text = AliasDialog.Ask(this, d.Name, d.Alias);
        if (text is null) return;
        if (!await DeviceNames.SetAsync(aliasKey, d.Name, text))
            MessageDialog.Show(L.AliasTitle, L.AliasNotSaved, owner: this);
    }

    /// <summary>Shows the current aliases on the list and the header from the last overview.</summary>
    private void ApplyAliases()
    {
        if (_items.Count == 0) return;
        _items = DeviceList.Build(_overview, Environment.MachineName, DeviceNames.Aliases);
        if (_items.All(i => i.Key != _selected)) _selected = DeviceList.SelfKey;
        RenderRail();
        RenderHeader(Selected());
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => Rename(_selected);

    private ContextMenu? TileMenu(DeviceItem d)
    {
        var sendKey = DropKey(d); // shown in the design preview too, where sending does nothing
        if (d.AliasKey is null && sendKey is null) return null; // a PC linked here that hasn't said its id yet
        var menu = new ContextMenu { FontFamily = Ui };
        if (sendKey is not null)
        {
            // What is already copied, straight to this device (M-80); greyed out while nothing is copied.
            var send = new MenuItem { Header = L.TileSendClipboard };
            send.Click += (_, _) => SendClipboard(sendKey);
            menu.Items.Add(send);
            menu.Opened += (_, _) =>
            {
                var any = ClipboardHasContent();
                send.IsEnabled = any;
                send.Header = any ? L.TileSendClipboard : L.TileSendClipboardEmpty;
            };
            if (d.AliasKey is not null) menu.Items.Add(new Separator());
        }
        if (d.AliasKey is not { } aliasKey) return menu;
        var set = new MenuItem { Header = d.Alias is null ? L.AliasSet : L.AliasChange };
        set.Click += (_, _) => Rename(d.Key);
        menu.Items.Add(set);
        if (d.Alias is not null)
        {
            var clear = new MenuItem { Header = L.AliasClear };
            clear.Click += async (_, _) =>
            {
                if (!await DeviceNames.SetAsync(aliasKey, d.Name, "")) MessageDialog.Show(L.AliasTitle, L.AliasNotSaved, owner: this);
            };
            menu.Items.Add(clear);
        }
        return menu;
    }

    // ── Device list ──

    private void RenderRail()
    {
        RailPanel.Children.Clear();
        string? group = null;
        foreach (var d in _items)
        {
            var g = d.Role == DeviceRole.Self ? L.RailThisPc : d.IsPc ? L.RailPcs : L.RailPhones;
            if (g != group)
            {
                group = g;
                var head = Label(g, InkSoft, 11);
                head.Margin = new Thickness(6, RailPanel.Children.Count == 0 ? 0 : 12, 0, 6);
                RailPanel.Children.Add(head);
            }
            RailPanel.Children.Add(Tile(d));
        }
        // Old entries a reinstalled phone left behind (M-72): left out of the list above, cleaned up where they are listed.
        if (_overview is { Replaced: > 0 } overview)
        {
            var note = Text(L.RailReplaced(overview.Replaced) + " ", 11, InkSoft, wrap: true);
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(L.RailReplacedClean));
            link.Click += (_, _) => ShowTab(DashTab.Settings, SettingsTab.Phone);
            note.Inlines.Add(link);
            note.Margin = new Thickness(6, 14, 6, 0);
            RailPanel.Children.Add(note);
        }
        if (_items.Count == 1)
        {
            var hint = Text(_source.FeatureEnabled ? L.DevNone : L.DevFeatureOff, 11.5, InkSoft, wrap: true);
            hint.Margin = new Thickness(6, 14, 6, 0);
            RailPanel.Children.Add(hint);
        }
        else if (_items.Any(i => DropKey(i) is not null))
        {
            var hint = Text(L.DropHint, 10.5, InkSoft, wrap: true);
            hint.Margin = new Thickness(6, 14, 6, 0);
            RailPanel.Children.Add(hint);
        }
    }

    // ── Drops (M-66) ──

    /// <summary>
    /// Where a drop on <paramref name="d"/> goes, as a send target key: a phone paired here, or a PC this one is linked to.
    /// This PC and devices seen only through another PC take none.
    /// </summary>
    internal static string? DropKey(DeviceItem d) =>
        d.Role == DeviceRole.Phone ? d.Key
        : d.IsPc && d.Key.StartsWith("hub:", StringComparison.Ordinal) ? LocalOpsBot.Core.Mobile.ClipTargetKeys.Pc(d.Key[4..])
        : null;

    // ── The clipboard (M-80) ──

    /// <summary>
    /// Where Ctrl+V on the Devices page sends what is copied: the selected device when it takes sends, else null — then the
    /// user picks the devices (this PC selected, or a device seen only through another PC).
    /// </summary>
    internal static string? PasteKey(IReadOnlyList<DeviceItem> items, string selected) =>
        items.FirstOrDefault(i => i.Key == selected) is { } d ? DropKey(d) : null;

    /// <summary>
    /// Whether Ctrl+V belongs to the control it was pressed in (#139): any text input (a text box, a password box, an
    /// editable list) or anything else that pastes on its own. Only elsewhere does it send what is copied.
    /// </summary>
    internal static bool TakesPaste(DependencyObject? source)
    {
        if (source is IInputElement input && ApplicationCommands.Paste.CanExecute(null, input)) return true;
        for (var d = source; d is not null;
             d = (d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : null) ?? LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or ComboBox { IsEditable: true }) return true;
            if (d is DashboardWindow) return false;
        }
        return false;
    }

    /// <summary>Sends what is copied to <paramref name="key"/> (or the devices picked) through the tray.</summary>
    private void SendClipboard(string? key)
    {
        if (_preview)
        {
            // Design preview: nothing is sent, but the message shows as it would, named after the device it would go to.
            var to = _items.FirstOrDefault(i => key is not null && DropKey(i) == key)?.Shown;
            ShowToast(to is null ? SendNoticeKind.Failed : SendNoticeKind.Sent,
                to is null ? L.ToastPreviewPick : L.ToastTextSent(to, "Homebase preview"));
            return;
        }
        if (TrayIconManager.Current is not { } tray) return;
        _ = tray.SendClipboardToAsync(key, NewFeedback());
    }

    // ── The send message (M-80) ──

    private int _toastSeq;
    /// <summary>Which send's message is up (0 = none, or the preview's).</summary>
    private int _toastOwner;
    private bool _toastShown;
    private readonly DispatcherTimer _toastHide = new();

    /// <summary>Where a send's report goes (#139).</summary>
    internal enum ToastRoute { Window, Balloon, Ignore }

    /// <summary>
    /// Where send <paramref name="seq"/>'s report goes, with <paramref name="latest"/> the newest send started here and
    /// <paramref name="shownSeq"/> the send whose message is up (null: none). The message belongs to the Devices page:
    /// with that page out of view (another page, the window hidden or minimized) an outcome comes as a balloon and
    /// progress is dropped. An older send's outcome never covers a newer send's message (it too comes as a balloon),
    /// and only the newest send shows its progress.
    /// </summary>
    internal static ToastRoute Route(int seq, int latest, int? shownSeq, SendNoticeKind kind, bool devicesInView)
    {
        if (kind == SendNoticeKind.Working) return seq == latest && devicesInView ? ToastRoute.Window : ToastRoute.Ignore;
        if (!devicesInView) return ToastRoute.Balloon;
        return shownSeq is { } shown && seq < shown ? ToastRoute.Balloon : ToastRoute.Window;
    }

    /// <summary>Whether the Devices page, where sends start and report, is in front and on screen.</summary>
    private bool DevicesInView => IsVisible && WindowState != WindowState.Minimized && _tab == DashTab.Devices;

    /// <summary>
    /// A send's report to this window: its progress and outcome slide up at the bottom of the Devices page. Backing out
    /// (closing the picker) takes the message away, unless a later send has put its own there since.
    /// </summary>
    private SendFeedback NewFeedback()
    {
        var seq = ++_toastSeq;
        return new SendFeedback(
            (kind, text) => Dispatcher.BeginInvoke(() =>
            {
                switch (Route(seq, _toastSeq, _toastShown ? _toastOwner : null, kind, DevicesInView))
                {
                    case ToastRoute.Window:
                        _toastOwner = seq;
                        ShowToast(kind, text);
                        break;
                    case ToastRoute.Balloon:
                        TrayIconManager.Current?.ShowSendNotice(kind, text);
                        break;
                }
            }),
            () => Dispatcher.BeginInvoke(() => { if (seq == _toastSeq) SlideToast(show: false); }));
    }

    /// <summary>Takes the message away at once: the Devices page went out of view, and the message with it (#139).</summary>
    private void HideToastNow()
    {
        _toastHide.Stop();
        if (!_toastShown) return;
        _toastShown = false;
        SendToast.BeginAnimation(OpacityProperty, null);
        SendToast.Opacity = 0;
        SendToast.Visibility = Visibility.Collapsed;
    }

    private void ShowToast(SendNoticeKind kind, string text)
    {
        // The whole message takes the outcome's colours: blue into violet while sending, green into teal once sent,
        // amber into coral when it wasn't.
        var (from, to, mark) = kind switch
        {
            SendNoticeKind.Working => (Color.FromRgb(0x4A, 0x6C, 0xF0), Color.FromRgb(0x7B, 0x4F, 0xD6), "↑"),
            SendNoticeKind.Failed => (Color.FromRgb(0xF0, 0x9A, 0x2A), Color.FromRgb(0xD9, 0x4F, 0x3D), "!"),
            _ => (Color.FromRgb(0x2F, 0xB0, 0x63), Color.FromRgb(0x14, 0x8A, 0x8A), kind == SendNoticeKind.Started ? "↑" : "✓"),
        };
        var fill = new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
        fill.Freeze();
        var ink = new SolidColorBrush(Color.FromRgb((byte)((from.R + to.R) / 2), (byte)((from.G + to.G) / 2), (byte)((from.B + to.B) / 2)));
        ink.Freeze();
        SendToast.Background = fill;
        SendToastMark.Foreground = ink;
        SendToastMark.Text = mark;
        SendToastText.Text = text;
        // Already up (sending → sent): a little pop says the outcome arrived.
        if (_toastShown && kind != SendNoticeKind.Working) Pop(1.06, 1, 260);
        // "Sending…" stays until the outcome replaces it; an outcome goes after a while (a failure stays longer), and
        // the bar along the bottom runs down until then.
        _toastHide.Stop();
        SendToastTimerScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        SendToastTrack.Visibility = kind == SendNoticeKind.Working ? Visibility.Collapsed : Visibility.Visible;
        if (kind != SendNoticeKind.Working)
        {
            _toastHide.Interval = TimeSpan.FromSeconds(kind == SendNoticeKind.Failed ? 6 : 3.5);
            _toastHide.Start();
            SendToastTimerScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(1, 0, _toastHide.Interval));
        }
        if (!_toastShown) SlideToast(show: true);
    }

    /// <summary>Slides the message up into view (fading in) or down out of it.</summary>
    private void SlideToast(bool show)
    {
        if (!show) _toastHide.Stop();
        if (show == _toastShown) return;
        _toastShown = show;
        var ease = new System.Windows.Media.Animation.CubicEase
        {
            EasingMode = show ? System.Windows.Media.Animation.EasingMode.EaseOut : System.Windows.Media.Animation.EasingMode.EaseIn,
        };
        var length = TimeSpan.FromMilliseconds(show ? 320 : 220);
        if (show)
        {
            SendToastShift.BeginAnimation(TranslateTransform.YProperty, null);
            SendToastShift.Y = 40;
            SendToast.Visibility = Visibility.Visible;
            // Rises with a slight overshoot and grows to full size, so it is hard to miss.
            Pop(0.9, 1, 320, overshoot: true);
        }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(show ? 1 : 0, length) { EasingFunction = ease };
        if (!show) fade.Completed += (_, _) => { if (!_toastShown) SendToast.Visibility = Visibility.Collapsed; };
        SendToast.BeginAnimation(OpacityProperty, fade);
        SendToastShift.BeginAnimation(TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(show ? 0 : 24, length)
            {
                EasingFunction = show ? new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.4 } : ease,
            });
    }

    /// <summary>Scales the message from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private void Pop(double from, double to, int ms, bool overshoot = false)
    {
        var grow = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = overshoot
                ? new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.4 }
                : new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        };
        SendToastScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        SendToastScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private void SendToast_Click(object sender, MouseButtonEventArgs e) => SlideToast(show: false);

    /// <summary>
    /// Whether anything sendable is copied: text, files or a picture. Only the formats are looked at, not the content
    /// (M-62: the content is read when the user sends). A busy clipboard counts as yes; the send then says so.
    /// </summary>
    private static bool ClipboardHasContent()
    {
        try
        {
            // "PNG" too: some apps copy a picture only in that format, which ClipboardShare reads (ContainsImage looks for a bitmap).
            return Clipboard.ContainsText() || Clipboard.ContainsFileDropList() || Clipboard.ContainsImage() || Clipboard.ContainsData("PNG");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return true;
        }
    }

    private static bool Droppable(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText);

    private void OnDragOver(DragEventArgs e, DeviceItem? d)
    {
        e.Effects = !_preview && _tab == DashTab.Devices && Droppable(e.Data) && (d is null || DropKey(d) is not null)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(DragEventArgs e, DeviceItem? d)
    {
        e.Handled = true;
        if (_preview || _tab != DashTab.Devices || TrayIconManager.Current is not { } tray) return;
        var key = d is null ? null : DropKey(d);
        if (d is not null && key is null) return;
        // How it goes shows in this window too (M-80).
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            _ = tray.SendPathsAsync(paths, key, NewFeedback());
        else if (e.Data.GetData(DataFormats.UnicodeText) is string { Length: > 0 } text)
            _ = tray.SendTextAsync(text, key, feedback: NewFeedback());
    }

    private Border Tile(DeviceItem d)
    {
        var on = d.Key == _selected;
        var g = Columns(Px(30), Star(), Auto);
        var glyph = Glyph(d.IsPc, on ? OnSlab : Ink, 20);
        glyph.VerticalAlignment = VerticalAlignment.Top;
        glyph.Margin = new Thickness(0, 2, 0, 0);
        g.Children.Add(At(glyph, 0));
        var text = new StackPanel();
        text.Children.Add(Text(d.Shown, 13, on ? OnSlab : Ink, FontWeights.SemiBold));
        text.Children.Add(Text(DeviceList.Summary(d), 11.5, on ? OnSlabSoft : InkSoft));
        // With an alias, the name the device reports stays in small print (as on the phone, M-36).
        var small = string.Join(" · ", new[] { d.Alias is null ? null : d.Name, RoleLine(d) }.Where(x => x is not null));
        if (small.Length > 0) text.Children.Add(Text(small, 10.5, on ? Accent : InkSoft));
        g.Children.Add(At(text, 1));
        var led = Led(d.Online ? LedOn : Idle, 8);
        led.VerticalAlignment = VerticalAlignment.Top;
        led.Margin = new Thickness(8, 5, 0, 0);
        g.Children.Add(At(led, 2));
        var tile = new Border
        {
            Background = on ? Slab : Brushes.Transparent,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 4),
            Cursor = Cursors.Hand,
            Child = g,
        };
        if (!on)
        {
            tile.MouseEnter += (_, _) => tile.Background = Plate;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        }
        tile.MouseLeftButtonUp += (_, _) => Select(d.Key);
        tile.ContextMenu = TileMenu(d);
        // A device that takes files lights up while something is dragged over it (M-66).
        tile.AllowDrop = true;
        tile.DragEnter += (_, e) => { if (!_preview && DropKey(d) is not null && Droppable(e.Data)) tile.Background = on ? Slab : Plate; };
        tile.DragLeave += (_, _) => tile.Background = on ? Slab : Brushes.Transparent;
        tile.DragOver += (_, e) => OnDragOver(e, d);
        tile.Drop += (_, e) =>
        {
            tile.Background = on ? Slab : Brushes.Transparent;
            OnDrop(e, d);
        };
        return tile;
    }

    private static string? RoleLine(DeviceItem d) => d.Role switch
    {
        DeviceRole.Hub or DeviceRole.LinkedHere when d.TwoWay => L.RoleBoth,
        DeviceRole.Hub => L.RoleHub,
        DeviceRole.LinkedHere => L.RoleLinkedHere,
        DeviceRole.ViaHub => L.DevVia(d.Via ?? ""),
        _ => null,
    };

    private void Select(string key)
    {
        if (key == _selected) return;
        _selected = key;
        _shownKey = null;
        RenderRail();
        DetailScroll.ScrollToTop();
        _ = RenderDetailAsync();
    }

    // ── Selected device ──

    private async Task RenderDetailAsync()
    {
        if (_items.Count == 0) return;
        var d = Selected();
        RenderHeader(d);
        var key = d.Key;

        // An Agent too old for live views is asked again now and then: the service may have been updated since.
        if (d.LiveTarget is { } target && _source.Connected && (!_source.LiveUnsupported || _ticks % 30 == 0))
        {
            var view = await _source.LiveAsync(target);
            if (key != _selected) return; // the user moved on while we waited
            if (view is not null && ShowLive(d, view)) return;
        }

        if (d.Role == DeviceRole.Self && !_source.Connected)
        {
            // No bridge: this PC from the Tray's own collectors, every other second.
            if (_shownKey == key && _ticks % 2 != 0) return;
            var m = await Task.Run(() => _metrics.CollectAsync(CancellationToken.None));
            var disks = await Task.Run(() => _disk.CollectAsync(CancellationToken.None));
            var net = await Task.Run(() => _network.CollectAsync(CancellationToken.None));
            if (key != _selected) return;
            SetPill(LedOn, L.PillThisPc);
            Show(key, PcSummaryView.BuildLocal(m.Success ? m.Snapshot : null, disks.Success ? disks.Snapshot ?? Array.Empty<DiskSnapshot>() : Array.Empty<DiskSnapshot>(),
                net.Success ? net.Snapshot : null, !_source.FeatureEnabled ? L.DetSelfFeatureOff : L.DetSelfNoAgent));
            return;
        }

        // Last reports only: phones, PCs seen through another PC, and PCs that can't be viewed live now.
        if (_shownKey == key && _ticks % 4 != 1) return;
        if (!d.IsPc)
        {
            SetPill(d.Online ? LedOn : Idle, d.Online ? L.PillOnline(Ago(d)) : L.PillOffline(Ago(d)));
            Show(key, PhoneView.Build(d));
            return;
        }
        SetPill(d.Online ? LedOn : Idle, d.Online ? L.PillLastReport(Ago(d)) : L.PillOffline(Ago(d)));
        Show(key, PcSummaryView.Build(d, SummaryReason(d)));
    }

    /// <summary>Shows a live answer; false when there is nothing live to show (then the last report is shown).</summary>
    private bool ShowLive(DeviceItem d, LiveView view)
    {
        var snapshot = view.Snapshot;
        switch (view.State)
        {
            case LiveViewState.Live when snapshot is not null:
                SetPill(LedOn, L.PillLive(ViaLabel(view.Via)));
                LiveViewFor(d).Notice(null);
                _live!.Update(snapshot);
                return true;
            case LiveViewState.Connecting:
                SetPill(Accent, d.Role switch
                {
                    DeviceRole.Self => L.PillStarting,
                    DeviceRole.LinkedHere => L.PillAsking,
                    _ => L.PillConnecting,
                });
                if (snapshot is not null)
                {
                    LiveViewFor(d).Notice(L.DetReconnecting);
                    _live!.Update(snapshot);
                }
                else if (_shownKey != d.Key)
                {
                    Show(d.Key, Waiting(d.Role switch
                    {
                        DeviceRole.Self => L.DetCollecting,
                        DeviceRole.LinkedHere => L.DetAskingShare(d.Shown),
                        _ => L.DetConnectingTo(d.Shown),
                    }));
                }
                return true;
            case LiveViewState.Unreachable when snapshot is not null:
                SetPill(LedOff, L.PillNoAnswer);
                LiveViewFor(d).Notice(L.DetStale(view.At is { } at ? Fmt.Ago(at, DateTimeOffset.UtcNow) : "—"));
                _live!.Update(snapshot);
                return true;
            default:
                return false;
        }
    }

    private PcLiveView LiveViewFor(DeviceItem d)
    {
        if (_live is null || _liveKey != d.Key || _shownKey != d.Key)
        {
            if (!_histories.TryGetValue(d.Key, out var h)) _histories[d.Key] = h = new History();
            _live = new PcLiveView(h);
            _liveKey = d.Key;
            Show(d.Key, _live.Root);
        }
        return _live;
    }

    private void Show(string key, FrameworkElement content)
    {
        DetailHost.Content = content;
        if (_liveKey == key && content != _live?.Root) _liveKey = null;
        _shownKey = key;
    }

    private static FrameworkElement Waiting(string text)
    {
        var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0) };
        var t = Text(text, 13, OnSlabSoft, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.MaxWidth = 560;
        p.Children.Add(t);
        var bar = new MeterBar { Width = 220, Margin = new Thickness(0, 16, 0, 0) };
        bar.Set(0, MeterOk);
        p.Children.Add(bar);
        return SlabPanel(p);
    }

    private string? SummaryReason(DeviceItem d)
    {
        if (d.Role == DeviceRole.ViaHub) return L.DetViaHubOnly(d.Via ?? "");
        if (!_source.Connected) return null;
        if (_source.LiveUnsupported) return L.DetAgentTooOld;
        if (!d.Online) return d.Role != DeviceRole.Hub ? L.DetPcOffline
            : d.Error == LinkErrors.Rejected ? L.DevHubRejected
            // It answers but refuses this PC's presence (#113): its notifications wait for that, so say it.
            : LinkErrors.IsRefused(d.Error) ? L.DetHubRefused(d.Error!, d.RelayWaiting)
            : L.DetPcOffline;
        if (d.Role == DeviceRole.LinkedHere && d.Status?.AppVersion is { } v) return L.DetPcTooOld(v);
        return L.DetNoLiveYet;
    }

    private static string ViaLabel(string? via) => via switch
    {
        MobileTransport.Lan => "LAN",
        MobileTransport.Tailscale => "Tailscale",
        MobileTransport.Loopback => "loopback",
        "shared" => L.ViaShared,
        "self" => L.PillThisPc,
        _ => via ?? "",
    };

    private static string Ago(DeviceItem d) => d.LastSeen is { } at ? Fmt.Ago(at, DateTimeOffset.UtcNow) : "—";

    private void SetPill(Brush led, string text)
    {
        LiveLed.Fill = led;
        LiveText.Text = text;
    }

    private void RenderHeader(DeviceItem d)
    {
        HeaderGlyphBox.Child = Glyph(d.IsPc, OnSlab, 24);
        HeaderName.Text = d.Shown;
        RenameButton.Visibility = d.AliasKey is null ? Visibility.Collapsed : Visibility.Visible;
        var s = d.Status;
        var parts = new List<string>();
        if (d.Alias is not null) parts.Add(d.Name);
        if (!d.IsPc && d.Model is { } model) parts.Add(model);
        if (s?.Os is { } os) parts.Add(os);
        if (s?.AppVersion is { } v) parts.Add("Homebase v" + v);
        parts.Add(d.Role switch
        {
            DeviceRole.Self => L.HeadSelf,
            DeviceRole.Hub or DeviceRole.LinkedHere when d.TwoWay => L.HeadBoth,
            DeviceRole.Hub => L.HeadHub,
            DeviceRole.LinkedHere => L.HeadLinkedHere,
            DeviceRole.Phone => L.HeadPhone,
            _ => L.DevVia(d.Via ?? ""),
        });
        HeaderSub.Text = string.Join("  ·  ", parts);

        HeaderChips.Children.Clear();
        WarningBox.Visibility = Visibility.Collapsed;
        RenderQuickLine(d);
        RenderScreenControl(d);
        if (d.Role == DeviceRole.Self && _connections is { } c)
        {
            Chip(L.DashForwarding, c.Forwarding ? (c.AutostartOff || c.Unregistered ? ChipTone.Warn : ChipTone.On) : ChipTone.Off, SettingsTab.Forwarding);
            Chip(L.ChipPhoneLink, c.Phone ? ChipTone.On : ChipTone.Off, SettingsTab.Phone);
            Chip(L.DashTelegram, c.Readiness is { TokenConfigured: true, ChatConfigured: true } ? ChipTone.On : ChipTone.Off, SettingsTab.Telegram);
            if (c.Forwarding && (c.AutostartOff || c.Unregistered))
            {
                WarningText.Text = c.Unregistered ? L.ForwardingUserNotRegistered : L.ForwardingOnAutostartOff;
                WarningBox.Visibility = Visibility.Visible;
            }
        }
        else if (d.Phones > 0) // a linked PC's own phones (only a link from this PC knows them)
        {
            Chip(L.DevHubPhones(d.Phones), ChipTone.Off, SettingsTab.Phone);
        }
    }

    // ── Android screen control (M-91~M-93) ──
    private bool _screenEnabled = ScreenControlSettings.Enabled;
    private bool _screenBusy;
    private (string Key, string Text, DateTime AtUtc)? _screenNote;

    /// <summary>
    /// How long the last attempt's line stays (#166): hours later "couldn't reach the device" would read as the state now.
    /// The device list refreshes every few seconds, so the line goes on the next render after this.
    /// </summary>
    private static readonly TimeSpan ScreenNoteKeep = TimeSpan.FromMinutes(3);

    private void RenderScreenControl(DeviceItem d)
    {
        if (d.Role != DeviceRole.Phone || !_screenEnabled)
        {
            ScreenBox.Visibility = Visibility.Collapsed;
            return;
        }
        ScreenBox.Visibility = Visibility.Visible;
        var open = ScreenControl.IsOpen(d.Key);
        ScreenButton.Content = open ? L.ScButtonOpen : L.ScButton;
        ScreenButton.IsEnabled = !_screenBusy && (d.Online || open);
        if (!_screenBusy && _screenNote is { } old && DateTime.UtcNow - old.AtUtc > ScreenNoteKeep) _screenNote = null;
        ScreenNote.Text = _screenNote is { } n && n.Key == d.Key ? n.Text : d.Online || open ? "" : L.ScOffline;
    }

    private async void Screen_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0 || _screenBusy) return;
        var d = Selected();
        if (d.Role != DeviceRole.Phone) return;
        _screenBusy = true;
        _screenNote = (d.Key, L.ScConnecting, DateTime.UtcNow);
        RenderScreenControl(d);
        try
        {
            var r = await ScreenControl.OpenAsync(d.Key, d.Shown, d.Model, d.Status?.LanIpv4);
            _screenNote = (d.Key, r.Outcome switch
            {
                ScreenOutcome.Opened => L.ScOpened(r.Path ?? "adb"),
                ScreenOutcome.AlreadyOpen => L.ScAlreadyOpen,
                ScreenOutcome.NoScrcpy => L.ScNoScrcpy,
                ScreenOutcome.NoAdb => L.ScNoAdb,
                ScreenOutcome.Unauthorized => L.ScUnauthorized,
                ScreenOutcome.WrongDevice => L.ScWrongDevice(r.Detail ?? "?"),
                ScreenOutcome.LaunchFailed => L.ScLaunchFailed(r.Detail),
                _ => L.ScNotFound,
            }, DateTime.UtcNow);
        }
        finally
        {
            _screenBusy = false;
            if (_items.Count > 0) RenderScreenControl(Selected());
        }
    }

    private bool? _archiverRunning;
    /// <summary>The quick-receive range as last read (every few seconds while the line is in view); null until then.</summary>
    private QuickClipPrefs? _quickPrefs;

    /// <summary>
    /// This PC's quick receive from phones (M-78), under its chips: the range, whether Threads Archiver runs (when Threads
    /// links are in range), and today's count and last time. Shown once the phone connection is on.
    /// </summary>
    private void RenderQuickLine(DeviceItem d)
    {
        if (d.Role != DeviceRole.Self || _connections is not { Phone: true } || _quickPrefs is not { } prefs)
        {
            QuickBox.Visibility = Visibility.Collapsed;
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var parts = new List<string> { L.QuickLineHead, L.QuickLineScope(prefs.Scope, prefs.Sites.FirstOrDefault(), prefs.Sites.Count) };
        var warn = false;
        if (QuickClipRange.CoversThreads(prefs) && _archiverRunning is { } running)
        {
            parts.Add(L.QuickLineArchiver(running));
            warn = !running;
        }
        parts.Add(L.QuickLineToday(QuickClipStats.Today(now)));
        if (QuickClipStats.Last is { } last) parts.Add(L.QuickLineLast(last));
        QuickText.Text = string.Join("  ·  ", parts);
        QuickBox.Background = warn ? Brush(0xFF, 0xF4, 0xDD) : Brush(0xEE, 0xF1, 0xF8);
        QuickBox.BorderBrush = warn ? Brush(0xEC, 0xAB, 0x37) : Brush(0xB9, 0xC2, 0xDE);
        QuickBox.ToolTip = L.ChipOpensSettings;
        QuickBox.Visibility = Visibility.Visible;
    }

    private void QuickBox_Click(object sender, MouseButtonEventArgs e) => ShowTab(DashTab.Settings, SettingsTab.Phone);

    private enum ChipTone { On, Off, Warn }

    /// <summary>A status chip; clicking it opens the Settings area that changes it.</summary>
    private void Chip(string text, ChipTone tone, SettingsTab area)
    {
        var (bg, fg, mark) = tone switch
        {
            ChipTone.On => (Brush(0xE1, 0xF3, 0xE6), Brush(0x1E, 0x6B, 0x34), "● "),
            ChipTone.Warn => (Brush(0xFF, 0xEE, 0xC8), Brush(0x8A, 0x5A, 0x00), "▲ "),
            _ => (Brush(0xE8, 0xEB, 0xF4), InkSoft, "○ "),
        };
        var pill = Pill(mark + text, bg, fg, 11);
        pill.Margin = new Thickness(0, 0, 6, 4);
        pill.Cursor = Cursors.Hand;
        pill.ToolTip = L.ChipOpensSettings;
        pill.MouseLeftButtonUp += (_, _) => ShowTab(DashTab.Settings, area);
        HeaderChips.Children.Add(pill);
    }

    private static Brush Brush(byte r, byte g, byte b)
    {
        var x = new SolidColorBrush(Color.FromRgb(r, g, b));
        x.Freeze();
        return x;
    }

    // ── Service badge ──

    private static bool SafeForwardingEnabled()
    {
        try { return TrayConfig.IsNotificationForwardingEnabled(); } catch { return false; }
    }

    private static ServiceStatusInfo ReadServiceStatus()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            var status = sc.Status; // throws if the service does not exist
            return new ServiceStatusInfo(status.ToString(), status == ServiceControllerStatus.Running, Installed: true);
        }
        catch
        {
            return new ServiceStatusInfo("", false, Installed: false);
        }
    }

    private void ApplyServiceStatus(ServiceStatusInfo svc)
    {
        if (svc.Running)
        {
            AgentStatusText.Text = L.BadgeRunning.TrimStart('●', ' ');
            StatusLed.Fill = LedOn;
        }
        else if (!svc.Installed)
        {
            AgentStatusText.Text = L.BadgeNotInstalled.TrimStart('●', ' ');
            StatusLed.Fill = Idle;
        }
        else
        {
            AgentStatusText.Text = L.BadgeStopped(svc.StatusText).TrimStart('●', ' ');
            StatusLed.Fill = LedOff;
        }
    }

    private void AddDevice_Click(object sender, RoutedEventArgs e) => ShowTab(DashTab.Settings, SettingsTab.Phone);

    private void RefreshDevices_Click(object sender, RoutedEventArgs e) => RefreshDevices();

    /// <summary>
    /// The list's refresh (M-59, the button or F5): the Agent tries every linked PC now and syncs the group
    /// instead of waiting for its next turn, then the list is read again at once. The icon turns meanwhile.
    /// </summary>
    private async void RefreshDevices()
    {
        if (_reconnecting) return;
        _reconnecting = true;
        RefreshButton.IsEnabled = false;
        RefreshButton.ToolTip = L.DashRefreshing;
        var spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
            { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, spin);
        try
        {
            var result = await _source.RefreshAsync();
            if (result is not null) TrayLog.Info("dashboard", $"Refresh: {result.Reached} of {result.Pcs} linked PC(s) answered");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            TrayLog.Info("dashboard", $"Refresh failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
            RefreshButton.ToolTip = L.DashRefreshTip;
            RefreshButton.IsEnabled = true;
            _reconnecting = false;
        }
        // Read the list on the next tick even when a tick is running now.
        _reread = true;
        Refresh();
    }

    /// <summary>
    /// Shows the window if it is hidden (near the tray, as a tray click does), otherwise restores and
    /// raises it where it is — for the tray menu, a notification balloon and the setup checklist.
    /// </summary>
    public void BringForward()
    {
        // A prewarm is off screen: show it near the tray as if it had been hidden.
        if (EndPrewarm(hide: false) || !IsVisible)
        {
            ShowNearTray();
            return;
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    // Tray-popup behaviour: anchor bottom-right above the taskbar and bring it to the foreground.
    // Closing (X) hides rather than destroys, so the same instance reopens on the next tray click.
    // It intentionally does NOT auto-hide on deactivation: launched from the WinForms tray icon this is
    // a background process, so the window used to lose focus and hide itself before it even painted.
    public void ShowNearTray()
    {
        EndPrewarm(hide: false);
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Width = Math.Min(Width, wa.Width - 16);
        Height = Math.Min(Height, wa.Height - 16);
        Left = Math.Max(wa.Left, wa.Right - Width - 8);
        Top = Math.Max(wa.Top, wa.Bottom - Height - 8);

        Show();
        // A plain Activate() from a background app often fails to take the foreground; the brief
        // Topmost flip reliably raises the window to the front without pinning it always-on-top.
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private bool _prewarming;
    private bool _prewarmed;
    private bool _firstShowReported;
    private System.Diagnostics.Stopwatch? _prewarmClock;

    /// <summary>A first show slower than this is logged as a warning: the prewarm did not do its job.</summary>
    internal const int SlowFirstShowMs = 500;

    /// <summary>
    /// Logs, once per tray run, how long the first click took to show this window, counted from
    /// <paramref name="clickedAt"/> (a <see cref="System.Diagnostics.Stopwatch"/> timestamp) to when the dispatcher
    /// has drawn it, and whether it had been prepared ahead. A line over <see cref="SlowFirstShowMs"/> is a warning,
    /// so a window that has grown slow again shows up in tray.log.
    /// </summary>
    internal void ReportFirstShow(long clickedAt)
    {
        if (_firstShowReported) return;
        _firstShowReported = true;
        var prepared = _prewarmed;
        Dispatcher.BeginInvoke(() =>
        {
            var ms = (long)System.Diagnostics.Stopwatch.GetElapsedTime(clickedAt).TotalMilliseconds;
            var line = $"First click showed the Homebase window in {ms} ms ({(prepared ? "prepared ahead" : "not prepared ahead")})";
            if (ms > SlowFirstShowMs) TrayLog.Warn("Dashboard", $"{line}; slower than {SlowFirstShowMs} ms");
            else TrayLog.Info("Dashboard", line);
        }, DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Off screen, the nearest monitor may be another, shorter one than the one the window will be shown on:
    /// fitting to it would shrink the window, and the hide would save that size (<see cref="Prewarm"/>).
    /// <see cref="ShowNearTray"/> fits the window to the work area it is shown in.
    /// </summary>
    protected override bool FitsToWorkArea => !_prewarming;

    /// <summary>
    /// The window's first show did its one-time work — the window handle, every template, the first
    /// layout and paint, and compiling all that code — while the user waited: 1–3 s from a tray click
    /// (0.5–1 s even with the window already built). The tray calls this once soon after it starts, so
    /// that work is done ahead: the window is shown off screen, without taking the focus or a taskbar
    /// button, and hidden again as soon as it has painted. A tray click meanwhile just shows it
    /// (<see cref="EndPrewarm"/>).
    /// </summary>
    internal void Prewarm()
    {
        // Only a window that has never been shown: afterwards the work is done and the user may be using it.
        if (_prewarming || IsVisible || new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero) return;
        _prewarming = true;
        _prewarmClock = System.Diagnostics.Stopwatch.StartNew();
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = SystemParameters.WorkArea.Top;
        // The first paint raises ContentRendered once; by then everything a tray click would wait for has run.
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() => EndPrewarm(hide: true), DispatcherPriority.Background);
        Show();
    }

    /// <summary>
    /// Ends a <see cref="Prewarm"/> still under way: hidden again, or kept for a show the user asked for.
    /// True if one was under way.
    /// </summary>
    private bool EndPrewarm(bool hide)
    {
        if (!_prewarming) return false;
        if (hide) Hide(); // still prewarming here, so the hide saves no size
        _prewarming = false;
        _prewarmed = hide;
        var ms = _prewarmClock?.ElapsedMilliseconds ?? 0;
        TrayLog.Info("Dashboard", hide
            ? $"Prepared the Homebase window in {ms} ms"
            : $"Asked to show the Homebase window while preparing it ({ms} ms in); shown without waiting for the rest");
        ShowInTaskbar = true;
        ShowActivated = true;
        return true;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_preview) DashboardPrefs.Save(this, _selected);
        // During a programmatic shutdown (e.g. an auto-update restart) let the close proceed;
        // otherwise a tray click / X hides the dashboard so the same instance reopens later.
        if (App.IsShuttingDown || _preview) { base.OnClosing(e); return; }
        e.Cancel = true;
        Hide();
    }

    private readonly record struct ServiceStatusInfo(string StatusText, bool Running, bool Installed);

    private sealed record Connections(ReadinessSnapshot Readiness, bool Forwarding, bool Phone, bool AutostartOff, bool Unregistered);
}

/// <summary>The dashboard's size and selected device, per Windows user (<c>%LOCALAPPDATA%\Homebase\dashboard.json</c>).</summary>
internal static class DashboardPrefs
{
    private static string PathName => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Homebase", "dashboard.json");

    private sealed record Prefs(double Width, double Height, string? Selected);

    public static void Load(Window w, out string? selected)
    {
        selected = null;
        try
        {
            if (!File.Exists(PathName)) return;
            var p = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(PathName));
            if (p is null) return;
            if (p.Width >= w.MinWidth && p.Width < 4000) w.Width = p.Width;
            if (p.Height >= w.MinHeight && p.Height < 3000) w.Height = p.Height;
            selected = p.Selected;
        }
        catch (Exception) { /* a broken file just means the defaults */ }
    }

    public static void Save(Window w, string? selected)
    {
        try
        {
            if (w.WindowState != WindowState.Normal) return;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName, JsonSerializer.Serialize(new Prefs(w.ActualWidth > 0 ? w.ActualWidth : w.Width,
                w.ActualHeight > 0 ? w.ActualHeight : w.Height, selected)));
        }
        catch (Exception) { /* preferences are a convenience */ }
    }
}
