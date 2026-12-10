using System.Windows;
using System.Windows.Controls;
using LocalOpsBot.Tray.Services;
using LocalOpsBot.Tray.Services.Mobile;

namespace LocalOpsBot.Tray;

/// <summary>
/// Settings › Screen control (DECISIONS M-91~M-93): turn it on, see whether scrcpy and adb are here and install scrcpy with
/// winget on a click, and pair or connect a device's wireless debugging. Applies at once (per-user, no administrator).
/// </summary>
public partial class ScreenControlPanel : UserControl
{
    private bool _busy;

    public ScreenControlPanel()
    {
        InitializeComponent();
        Loaded += async (_, _) => await SyncAsync();
    }

    private async Task SyncAsync()
    {
        var on = ScreenControlSettings.Enabled;
        EnabledBox.IsChecked = on;
        StateText.Text = on ? L.ScStateOn : L.ScStateOff;

        ScrcpyText.Text = L.ScChecking;
        AdbLine.Text = "";
        var tools = await Task.Run(ScreenTools.Find);
        var version = tools.Scrcpy is null ? null : await ScreenTools.ScrcpyVersionAsync(tools.Scrcpy);
        ScrcpyText.Text = tools.Scrcpy is null ? L.ScScrcpyMissing : L.ScScrcpyFound(version ?? "?", tools.Scrcpy);
        AdbLine.Text = tools.Adb is null ? L.ScAdbMissing : L.ScAdbFound(tools.Adb);
        InstallBox.Visibility = tools.Scrcpy is null ? Visibility.Visible : Visibility.Collapsed;
        PairButton.IsEnabled = ConnectButton.IsEnabled = tools.Adb is not null && !_busy;
    }

    private async void Enabled_Click(object sender, RoutedEventArgs e)
    {
        ScreenControlSettings.SetEnabled(EnabledBox.IsChecked == true);
        await SyncAsync();
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        InstallButton.IsEnabled = false;
        InstallStatus.Visibility = Visibility.Visible;
        InstallStatus.Text = L.ScInstalling;
        try
        {
            var error = await MobileComponents.InstallAsync(ScreenTools.ScrcpyPackage);
            InstallStatus.Text = error is null && (await ScreenControl.FindToolsAsync()).Scrcpy is not null
                ? L.ScInstalled
                : L.ScInstallFailed(error ?? L.ScScrcpyMissing);
            TrayLog.Info("ScreenControl", error is null ? "scrcpy installed with winget." : $"scrcpy install failed: {error}");
        }
        finally
        {
            _busy = false;
            InstallButton.IsEnabled = true;
            await SyncAsync();
        }
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text.Trim();
        var code = CodeBox.Text.Trim();
        if (AdbText.HostPort(address) is null) { Say(L.ScBadAddress); return; }
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) { Say(L.ScBadCode); return; }
        await RunAsync(async () =>
        {
            var (ok, detail) = await ScreenControl.PairAsync(address, code);
            CodeBox.Text = ""; // a used code is no good again; don't leave it on screen
            Say(ok ? L.ScPaired : L.ScPairFailed(detail));
        });
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text.Trim();
        if (AdbText.HostPort(address) is null) { Say(L.ScBadAddress); return; }
        await RunAsync(async () =>
        {
            var (ok, detail) = await ScreenControl.ConnectAddressAsync(address);
            Say(ok ? L.ScConnected : detail == "unauthorized" ? L.ScConnectUnauthorized : L.ScConnectFailed);
        });
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        PairButton.IsEnabled = ConnectButton.IsEnabled = false;
        Say(L.ScWorking);
        try { await work(); }
        finally
        {
            _busy = false;
            PairButton.IsEnabled = ConnectButton.IsEnabled = true;
        }
    }

    private void Say(string text)
    {
        PairStatus.Text = text;
        PairStatus.Visibility = Visibility.Visible;
    }
}
