using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Tray.Dashboard;
using LocalOpsBot.Tray.Services.Mobile;

namespace LocalOpsBot.Tray;

/// <summary>
/// Settings › Folders to phones (DECISIONS M-82): a card per folder this user offers — its phones (ticked), how it went
/// lately, [Tell phones now], [Open folder], [Stop]. Phones are the ones the Agent can send files to.
/// </summary>
public partial class FolderSharePanel : UserControl
{
    private IReadOnlyList<ClipTarget> _phones = Array.Empty<ClipTarget>();
    private bool _phonesKnown;

    public FolderSharePanel() => InitializeComponent();

    /// <summary>Reads the phones again and redraws (when the tab is shown).</summary>
    public async Task RefreshAsync()
    {
        var phones = await PhonesAsync();
        _phonesKnown = phones is not null;
        _phones = phones ?? Array.Empty<ClipTarget>();
        Render();
    }

    /// <summary>
    /// Phones paired with this PC (not the old entry of a reinstalled one): a folder doesn't need push — the phone asks.
    /// Null when the Agent can't say.
    /// </summary>
    private static async Task<IReadOnlyList<ClipTarget>?> PhonesAsync()
    {
        if (MobileHost.Client is not { IsConnected: true } client) return null;
        try
        {
            var reply = await client.RequestAsync(MobileBridge.OpDevicesOverview);
            if ((bool?)reply["ok"] != true || reply["payload"]?.Deserialize<DeviceOverview>(MobileProtocol.Json) is not { } overview) return null;
            var local = (overview.Local ?? Array.Empty<LocalDeviceInfo>()).Select(l => l.DeviceId).ToHashSet(StringComparer.Ordinal);
            return overview.Here.Devices
                .Where(d => d.Kind == DeviceKind.Phone && local.Contains(d.DeviceId))
                .Select(d => new ClipTarget(ClipTargetKeys.Device(d.DeviceId), d.Name, DeviceKind.Phone))
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    private void Render()
    {
        FolderList.Children.Clear();
        var folders = FolderShares.List();
        if (folders.Count == 0)
        {
            FolderList.Children.Add(new TextBlock { Text = L.FoldNone, Style = Style("Type.Micro"), Margin = new Thickness(4, 0, 0, 0) });
            return;
        }
        foreach (var folder in folders) FolderList.Children.Add(Card(folder));
    }

    private Border Card(FolderShare folder)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = folder.Label, Style = Style("Type.BodyStrong") });
        var exists = Directory.Exists(folder.Path);
        body.Children.Add(new TextBlock
        {
            Text = exists ? folder.Path : $"{folder.Path} — {L.FoldMissing}",
            Style = Style("Type.Micro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
        });

        var now = DateTimeOffset.UtcNow;
        var lines = new List<string>
        {
            folder.LastAskedAt is { } asked
                ? NameOf(folder.LastAskedBy) is { } who ? L.FoldAsked(who, Fmt.Ago(asked, now)) : L.FoldAskedAt(Fmt.Ago(asked, now))
                : L.FoldNeverAsked,
        };
        if (folder.LastSentAt is { } sent) lines.Add(L.FoldSent(folder.LastSentFiles, Fmt.Ago(sent, now)));
        if (folder.LastError is { } error) lines.Add(L.FoldError(error));
        body.Children.Add(new TextBlock
        {
            Text = string.Join("\n", lines), Style = Style("Type.Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });

        body.Children.Add(new TextBlock { Text = L.FoldPhones, Style = Style("Type.Label"), Margin = new Thickness(0, 10, 0, 4) });
        var phones = new WrapPanel();
        if (!_phonesKnown) body.Children.Add(new TextBlock { Text = L.FoldAgentDown, Style = Style("Type.Micro"), TextWrapping = TextWrapping.Wrap });
        else if (_phones.Count == 0) body.Children.Add(new TextBlock { Text = L.FoldNoPhones, Style = Style("Type.Micro"), TextWrapping = TextWrapping.Wrap });
        foreach (var phone in _phones)
        {
            var deviceId = ClipTargetKeys.DeviceId(phone.Key);
            if (deviceId is null) continue;
            var box = new CheckBox
            {
                Content = DeviceNames.Show(DeviceKind.Phone, phone.Name), IsChecked = folder.Phones.Contains(deviceId), Margin = new Thickness(0, 0, 16, 4),
            };
            box.Click += (_, _) => _ = SetPhoneAsync(folder.Id, deviceId, box.IsChecked == true);
            phones.Children.Add(box);
        }
        // Phones ticked before that the Agent doesn't list now (unpaired, or no push): kept until unticked.
        foreach (var gone in folder.Phones.Where(id => _phonesKnown && _phones.All(p => ClipTargetKeys.DeviceId(p.Key) != id)))
        {
            var box = new CheckBox { Content = $"{gone[..Math.Min(8, gone.Length)]} {L.FoldPhoneGone}", IsChecked = true, Margin = new Thickness(0, 0, 16, 4) };
            box.Click += (_, _) => _ = SetPhoneAsync(folder.Id, gone, box.IsChecked == true);
            phones.Children.Add(box);
        }
        body.Children.Add(phones);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var notify = new Button { Content = L.FoldNotify, Style = Style("Button.Carbon"), Margin = new Thickness(0, 0, 6, 0), IsEnabled = folder.Phones.Count > 0 };
        notify.Click += async (_, _) =>
        {
            notify.IsEnabled = false;
            try { await NotifyAsync(folder.Id, null); }
            finally { notify.IsEnabled = true; }
        };
        var open = new Button { Content = L.FoldOpen, Style = Style("Button.Carbon"), Margin = new Thickness(0, 0, 6, 0), IsEnabled = exists };
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder.Path}\"") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        var remove = new Button { Content = L.FoldRemove, Style = Style("Button.Carbon") };
        remove.Click += (_, _) =>
        {
            if (!MessageDialog.Show(L.FoldRemove, L.FoldRemoveAsk(folder.Label), L.FoldRemove, L.Cancel, Window.GetWindow(this))) return;
            FolderShares.Remove(folder.Id);
            FolderService.Reset();
            Render();
        };
        buttons.Children.Add(notify);
        buttons.Children.Add(open);
        buttons.Children.Add(remove);
        body.Children.Add(buttons);

        return new Border { Style = Style("Card"), Margin = new Thickness(0, 0, 0, 12), Child = body };
    }

    private string? NameOf(string? deviceId)
    {
        if (deviceId is null) return null;
        var phone = _phones.FirstOrDefault(p => ClipTargetKeys.DeviceId(p.Key) == deviceId);
        return phone is null ? null : DeviceNames.Show(DeviceKind.Phone, phone.Name);
    }

    private async Task SetPhoneAsync(string folderId, string deviceId, bool on)
    {
        if (FolderShares.Find(folderId) is not { } folder) return;
        var phones = on ? folder.Phones.Append(deviceId).ToList() : folder.Phones.Where(p => p != deviceId).ToList();
        var added = FolderShares.SetPhones(folderId, phones);
        Render();
        // A phone just given the folder hears of it now, to pick where it goes.
        if (added.Count > 0) await NotifyAsync(folderId, added);
    }

    private async Task NotifyAsync(string folderId, IReadOnlyList<string>? phones)
    {
        if (MobileHost.Client is not { IsConnected: true } client)
        {
            StatusText.Text = L.FoldAgentDown;
            return;
        }
        // The Agent must know the folder (and its phones) before it can push it.
        await client.PublishFoldersAsync();
        try
        {
            var reply = await client.RequestAsync(MobileBridge.OpFolderNotify, new FolderNotifyRequest(folderId, phones), timeout: TimeSpan.FromSeconds(30));
            var result = (bool?)reply["ok"] == true ? reply["payload"]?.Deserialize<FolderNotifyResult>(MobileProtocol.Json) : null;
            StatusText.Text = result is null ? L.FoldAgentDown : L.FoldNotified(result.Notified);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException)
        {
            StatusText.Text = L.FoldAgentDown;
        }
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = L.FoldPick };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var phones = _phones.Select(p => ClipTargetKeys.DeviceId(p.Key)).OfType<string>().ToList();
        // With one phone it is plainly that one; with more, the user ticks them on the card.
        var added = FolderShares.Add(dialog.FolderName, phones.Count == 1 ? phones : Array.Empty<string>());
        if (added is null)
        {
            StatusText.Text = L.FoldExists;
            return;
        }
        StatusText.Text = "";
        Render();
        if (added.Phones.Count > 0) await NotifyAsync(added.Id, added.Phones);
    }

    private Style Style(string key) => (Style)FindResource(key);
}
