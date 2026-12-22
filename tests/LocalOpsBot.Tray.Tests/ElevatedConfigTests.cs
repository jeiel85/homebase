using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json.Nodes;
using LocalOpsBot.Tray.Services;
using LocalOpsBot.Updater;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// What the tray hands to the elevated updater, which saves the config and the bot token. What the updater does with it:
/// ConfigSaverTests.
/// </summary>
public sealed class ElevatedConfigTests
{
    [Fact]
    public Task The_not_registered_note_can_appear_later_and_keeps_a_staged_change() => Wpf.Run(() =>
    {
        var settings = new SettingsPanel(); // nothing read yet: forwarding counts as off
        settings.ShowForwardingUser(false);
        Assert.Equal(System.Windows.Visibility.Collapsed, settings.FwUserWarning.Visibility);
        Assert.False(settings.ApplyForwardingButton.IsEnabled);

        settings.ShowForwardingUser(true); // refused after the page was first shown
        Assert.Equal(System.Windows.Visibility.Visible, settings.FwUserWarning.Visibility);
        Assert.True(settings.ApplyForwardingButton.IsEnabled);

        settings.ForwardingEnabledCheckBox.IsChecked = true; // staged, not applied
        settings.ShowForwardingUser(false);
        Assert.True(settings.ForwardingEnabledCheckBox.IsChecked);
        Assert.True(settings.ApplyForwardingButton.IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public void Turning_forwarding_on_registers_the_user_only_when_no_one_is()
    {
        var root = new JsonObject();
        NotificationForwardingConfigurator.Change(root, enabled: false, "S-1-5-21-1");
        Assert.Null(ElevatedConfig.GetString(root, "mobile", "userSid"));
        NotificationForwardingConfigurator.Change(root, enabled: true, "S-1-5-21-1");
        Assert.Equal("S-1-5-21-1", ElevatedConfig.GetString(root, "mobile", "userSid"));
        Assert.True((bool)root["notificationForwarding"]!["enabled"]!);

        // Someone turned the phone connection on: that user stays, whatever the spelling in the file.
        root = JsonNode.Parse("{\"Mobile\":{\"UserSid\":\"S-1-5-21-2\"}}")!.AsObject();
        NotificationForwardingConfigurator.Change(root, enabled: true, "S-1-5-21-1");
        Assert.Equal("S-1-5-21-2", (string?)root["Mobile"]!["UserSid"]);
        Assert.Null(root["mobile"]);
    }

    [Fact]
    public void Runs_the_installed_updater_and_keeps_the_token_off_its_command_line()
    {
        using var pipe = new SecretPipe(Token);
        var psi = ElevatedConfig.StartInfo(@"D:\Apps\Homebase\Tray\", @"C:\Temp\a b.json", "{}"u8.ToArray(), pipe);

        Assert.Equal(@"D:\Apps\Homebase\Agent\Homebase.Updater.exe", psi.FileName);
        Assert.Equal("runas", psi.Verb);
        Assert.Equal(["config", @"C:\Temp\a b.json", Convert.ToHexString(SHA256.HashData("{}"u8)), pipe.Name, pipe.Sha256], psi.ArgumentList);
        Assert.DoesNotContain(psi.ArgumentList, a => a.Contains(Token));

        psi = ElevatedConfig.StartInfo(@"D:\Apps\Homebase\Tray\", @"C:\Temp\a b.json", "{}"u8.ToArray(), token: null);
        Assert.Equal(3, psi.ArgumentList.Count);
    }

    [Fact]
    public async Task Without_the_updater_it_says_to_install_again()
    {
        // Next to the test assembly there is no ..\Agent\Homebase.Updater.exe; there is no fallback to PowerShell.
        var ex = await Assert.ThrowsAsync<FileNotFoundException>(() => ElevatedConfig.ApplyAsync(new JsonObject(), Token));
        Assert.Contains("Homebase-Setup.exe", ex.Message);
    }

    [Fact]
    public void Telegram_setup_changes_only_its_own_settings()
    {
        var root = JsonNode.Parse("""{"Telegram":{"AllowedChatIds":[1,2],"language":"ko"},"mobile":{"enabled":true}}""")!.AsObject();
        TelegramSetup.Change(root, -1001234567890);
        Assert.Equal("""{"Telegram":{"AllowedChatIds":[-1001234567890],"language":"ko","botToken":"ENV:HOMEBASE_TELEGRAM_TOKEN"},"mobile":{"enabled":true}}""",
            root.ToJsonString());
    }

    [Fact]
    public Task The_updater_gets_the_token_through_the_pipe() => Wpf.Run(async () =>
    {
        using var me = Process.GetCurrentProcess();
        using var pipe = new SecretPipe(Token, Self);
        pipe.Open();
        var host = new FakeHost();
        var save = SaveAsync(pipe, host);
        await pipe.SendAsync(me).WaitAsync(Limit);
        Assert.True(await save.WaitAsync(Limit));
        Assert.Equal(Token, host.Token);
    });

    // On the UI thread, as in the app: it logs, and TrayLogTests expects nothing else to write the log meanwhile.
    [Fact]
    public Task Another_program_that_connects_gets_nothing() => Wpf.Run(async () =>
    {
        // The process the tray started is another one, so this process is the stranger.
        using var updater = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            using var pipe = new SecretPipe(Token, Self);
            pipe.Open();
            var send = pipe.SendAsync(updater);
            for (var i = 0; i < 2; i++) // the second time too: the pipe is there again
            {
                await using var stranger = new NamedPipeClientStream(".", pipe.Name, PipeDirection.In, PipeOptions.Asynchronous);
                await stranger.ConnectAsync((int)Limit.TotalMilliseconds);
                Assert.Equal(0, await stranger.ReadAsync(new byte[256]).AsTask().WaitAsync(Limit));
            }
            Assert.False(send.IsCompleted);
            updater.Kill();
            await send.WaitAsync(Limit); // does not wait for a process that is gone
        }
        finally
        {
            if (!updater.HasExited) updater.Kill();
        }
    });

    [Fact]
    public async Task Only_administrators_may_connect()
    {
        using var me = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) return; // the CI runner is one
        using var pipe = new SecretPipe(Token);
        pipe.Open();
        await using var client = new NamedPipeClientStream(".", pipe.Name, PipeDirection.In, PipeOptions.Asynchronous);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync((int)Limit.TotalMilliseconds));
    }

    private const string Token = "123456:ABCDEFGHIJKLMNOPQRSTUVWXYZ_-0123";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private static SecurityIdentifier Self
    {
        get
        {
            using var me = WindowsIdentity.GetCurrent();
            return me.User!;
        }
    }

    private static async Task<bool> SaveAsync(SecretPipe pipe, FakeHost host)
    {
        var dir = Directory.CreateTempSubdirectory("homebase-config-").FullName;
        try
        {
            var staged = Path.Combine(dir, "staged.json");
            await File.WriteAllTextAsync(staged, "{}");
            return await new ConfigSaver(Path.Combine(dir, "config"), host, _ => { })
                .SaveAsync(staged, Convert.ToHexString(SHA256.HashData("{}"u8)), pipe.Name, pipe.Sha256);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class FakeHost : IConfigHost
    {
        public string? Token { get; private set; }
        public void SaveToken(string token) => Token = token;
        public void RestartService() { }
    }
}
