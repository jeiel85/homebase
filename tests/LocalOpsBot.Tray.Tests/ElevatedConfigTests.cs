using System.Text;
using System.Text.Json.Nodes;
using LocalOpsBot.Tray.Services;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// The elevated config write: the Agent (SYSTEM) runs what the config names, and the config is staged
/// in the user's %TEMP% — so the elevated step must apply only the bytes the Tray wrote.
/// </summary>
public sealed class ElevatedConfigTests
{
    private static readonly string Digest = ElevatedConfig.Sha256Hex(Encoding.UTF8.GetBytes("{}"));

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
    public void Applies_only_the_bytes_whose_hash_it_was_given()
    {
        var script = ElevatedConfig.BuildApplyScript(@"C:\Users\u\AppData\Local\Temp\homebase_cfg_1.json", Digest);

        Assert.Contains($"$expected = '{Digest}'", script);
        var read = script.IndexOf("ReadAllBytes($src)", StringComparison.Ordinal);
        var check = script.IndexOf("if ($actual -ne $expected)", StringComparison.Ordinal);
        var write = script.IndexOf("$out.Write($bytes", StringComparison.Ordinal);
        Assert.True(read > 0 && read < check && check < write);
        // The staged file is read once; nothing after the check reads it again.
        Assert.Equal(2, CountOf(script, "$src")); // its assignment and the one read
        Assert.DoesNotContain("Copy-Item", script);
        // Written as a new file, never into one that already exists (and may belong to someone else).
        Assert.Contains("[System.IO.FileMode]::CreateNew", script);
        // Put in place by one rename over the old file (#80): never deleted first, so it is never missing.
        Assert.Contains("[Microsoft.VisualBasic.FileIO.FileSystem]::MoveFile($staged, $configFile, $true)", script);
        Assert.DoesNotContain("Remove-Item -LiteralPath $configFile", script);
        Assert.DoesNotContain("Delete($configFile", script);
        // Only the staged copy is ever removed, when the rename fails.
        Assert.Equal(1, CountOf(script, "Remove-Item"));
        Assert.Contains("Remove-Item -LiteralPath $staged", script);
        Assert.DoesNotContain("File]::Replace", script); // that would carry the old file's owner and ACL over
    }

    [Fact]
    public void Quotes_the_staged_path_as_a_literal()
    {
        var script = ElevatedConfig.BuildApplyScript(@"C:\Users\O'Brien\cfg.json", Digest);
        Assert.Contains(@"$src = 'C:\Users\O''Brien\cfg.json'", script);
    }

    [Theory]
    [InlineData(@"C:\cfg.json", "abc")]
    [InlineData("C:\\cfg\n.json", null)]
    public void Rejects_bad_input(string path, string? sha256) =>
        Assert.Throws<ArgumentException>(() => ElevatedConfig.BuildApplyScript(path, sha256 ?? Digest));

    private static int CountOf(string s, string part)
    {
        var n = 0;
        for (var i = s.IndexOf(part, StringComparison.Ordinal); i >= 0; i = s.IndexOf(part, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}
