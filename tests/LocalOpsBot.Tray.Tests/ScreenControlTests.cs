using System.IO;
using LocalOpsBot.Tray.Services.Mobile;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>Android screen control (DECISIONS M-91~M-93, docs/ANDROID_SCREEN_CONTROL.md): reading adb, matching the device, scrcpy.</summary>
public class ScreenControlTests
{
    [Fact]
    public void Devices_are_read_with_their_state_and_model()
    {
        var output = """
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            192.168.45.31:5555     device product:TB320FC model:TB320FC device:TB320FC transport_id:2
            emulator-5560          device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:3
            adb-R5CX1234-AbCdEf._adb-tls-connect._tcp unauthorized transport_id:4
            10.0.0.9:5555          offline
            """;
        var list = AdbText.Devices(output);
        Assert.Equal(4, list.Count);
        Assert.Equal(new AdbDevice("192.168.45.31:5555", "device", "TB320FC"), list[0]);
        Assert.Equal("sdk_gphone64_x86_64", list[1].Model);
        Assert.Equal(new AdbDevice("adb-R5CX1234-AbCdEf._adb-tls-connect._tcp", "unauthorized", null), list[2]);
        Assert.Equal("offline", list[3].State);
    }

    [Fact]
    public void Wireless_debugging_services_are_read_from_mdns()
    {
        var output = "List of discovered mdns services\r\n"
            + "adb-R5CX1234-AbCdEf\t_adb-tls-connect._tcp\t192.168.45.40:37123\r\n"
            + "adb-R5CX1234-AbCdEf\t_adb-tls-pairing._tcp\t192.168.45.40:41011\r\n"
            + "something-else\t_http._tcp\t192.168.45.2:80\r\n";
        var list = AdbText.MdnsServices(output);
        Assert.Equal(2, list.Count);
        Assert.Equal(new AdbMdnsService("adb-R5CX1234-AbCdEf", AdbMdnsService.ConnectType, "192.168.45.40", 37123), list[0]);
        Assert.Equal("adb-R5CX1234-AbCdEf._adb-tls-connect._tcp", list[0].Serial);
        Assert.Equal("_adb-tls-pairing._tcp", list[1].Type);
    }

    [Theory]
    [InlineData("192.168.45.31:5555", "192.168.45.31", 5555)]
    [InlineData("100.127.251.7:37123", "100.127.251.7", 37123)]
    [InlineData("emulator-5560", null, 0)]
    [InlineData("192.168.45.31", null, 0)]
    [InlineData("192.168.45.31:0", null, 0)]
    [InlineData("192.168.45.31:70000", null, 0)]
    [InlineData("host.local:5555", null, 0)]
    [InlineData("adb-R5CX1234-AbCdEf._adb-tls-connect._tcp", null, 0)]
    public void An_address_is_an_ipv4_and_a_port(string s, string? host, int port)
    {
        var hp = AdbText.HostPort(s);
        if (host is null) Assert.Null(hp);
        else Assert.Equal((host, port), hp);
    }

    [Theory]
    [InlineData("connected to 192.168.45.31:5555", true)]
    [InlineData("already connected to 192.168.45.31:5555", true)]
    [InlineData("failed to connect to '192.168.45.31:5555': 대상 컴퓨터에서 연결을 거부했으므로 연결하지 못했습니다. (10061)", false)]
    [InlineData("cannot connect to 192.168.45.31:5555: 연결된 구성원으로부터 응답이 없어 연결하지 못했거나", false)]
    [InlineData("", false)]
    public void A_connect_succeeded_only_when_adb_says_so(string output, bool ok) => Assert.Equal(ok, AdbText.Connected(output));

    [Theory]
    [InlineData("Successfully paired to 192.168.45.40:41011 [guid=adb-R5CX1234-AbCdEf]", true)]
    [InlineData("Failed: Wrong password or connection was dropped.", false)]
    public void A_pairing_succeeded_only_when_adb_says_so(string output, bool ok) => Assert.Equal(ok, AdbText.Paired(output));

    [Theory]
    [InlineData("Lenovo TB320FC", "Lenovo", "TB320FC", true)]   // the app reports "Manufacturer Model"
    [InlineData("samsung SM-S921N", "samsung", "SM-S921N", true)]
    [InlineData("Lenovo TB320FC", null, "TB320FC", true)]        // adb devices -l gives the model only
    [InlineData("Google Pixel 7", "Google", "Pixel_7", true)]   // spaces as underscores in devices -l
    [InlineData("Lenovo TB320FC", "samsung", "SM-S921N", false)]
    [InlineData("Lenovo TB320FC", "Lenovo", "TB320", false)]
    [InlineData(null, "Lenovo", "TB320FC", true)]                // an app that reports no model: nothing to compare
    [InlineData("Lenovo TB320FC", "Lenovo", null, false)]
    public void The_device_reached_must_be_the_one_homebase_knows(string? reported, string? manufacturer, string? model, bool match) =>
        Assert.Equal(match, AdbText.ModelMatches(reported, manufacturer, model));

    [Fact]
    public void The_newest_scrcpy_folder_is_used()
    {
        var root = @"C:\Users\u\AppData\Local\Microsoft\WinGet\Packages\Genymobile.scrcpy_Microsoft.Winget.Source_8wekyb3d8bbwe";
        var picked = ScreenTools.PickNewest(new[]
        {
            Path.Combine(root, "scrcpy-win64-v3.3.1"),
            Path.Combine(root, "scrcpy-win64-v5.0.1"),
            Path.Combine(root, "scrcpy-win64-old"),
            Path.Combine(root, "scrcpy-win64-v5.0"),
        });
        Assert.Equal(Path.Combine(root, "scrcpy-win64-v5.0.1"), picked);
        Assert.Null(ScreenTools.PickNewest(Array.Empty<string>()));
    }

    [Fact]
    public void The_scrcpy_version_is_read_from_its_first_line()
    {
        Assert.Equal("5.0.1", ScreenTools.ScrcpyVersionOf("scrcpy 5.0.1 <https://github.com/Genymobile/scrcpy>\r\nDependencies (compiled / linked):"));
        Assert.Null(ScreenTools.ScrcpyVersionOf("'scrcpy' is not recognized"));
        Assert.Null(ScreenTools.ScrcpyVersionOf(null));
    }

    [SymlinkFact]
    public void A_linked_scrcpy_is_followed_to_its_real_folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hb-scrcpy-" + Guid.NewGuid().ToString("N"));
        var real = Path.Combine(dir, "scrcpy-win64-v5.0.1", "scrcpy.exe");
        var link = Path.Combine(dir, "links", "scrcpy.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        File.WriteAllText(real, "");
        try
        {
            File.CreateSymbolicLink(link, real);
            Assert.Equal(real, ScreenTools.ResolveLink(link));
            Assert.Equal(real, ScreenTools.ResolveLink(real)); // not a link: unchanged
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Scrcpy_opens_that_device_named_and_without_taking_its_sound()
    {
        var args = ScreenControl.ScrcpyArgs("192.168.45.31:5555", "거실 태블릿");
        Assert.Equal(new[] { "-s", "192.168.45.31:5555", "--window-title=거실 태블릿 — Homebase", "--keyboard=uhid", "--no-audio" }, args);
    }
}

/// <summary>The per-user switch (M-92): off unless the user turned it on, and a broken file means off.</summary>
public sealed class ScreenControlSettingsTests : IDisposable
{
    private readonly string _saved = ScreenControlSettings.PathName;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-screen-" + Guid.NewGuid().ToString("N"));

    public ScreenControlSettingsTests()
    {
        Directory.CreateDirectory(_dir);
        ScreenControlSettings.PathName = Path.Combine(_dir, "screen-control.json");
    }

    public void Dispose()
    {
        ScreenControlSettings.PathName = _saved;
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void It_is_off_until_turned_on_and_remembers()
    {
        Assert.False(ScreenControlSettings.Enabled);
        var raised = 0;
        void OnChanged() => raised++;
        ScreenControlSettings.Changed += OnChanged;
        try
        {
            ScreenControlSettings.SetEnabled(true);
            Assert.True(ScreenControlSettings.Enabled);
            ScreenControlSettings.SetEnabled(false);
            Assert.False(ScreenControlSettings.Enabled);
        }
        finally { ScreenControlSettings.Changed -= OnChanged; }
        Assert.Equal(2, raised);
    }

    [Fact]
    public void A_broken_file_means_off()
    {
        File.WriteAllText(ScreenControlSettings.PathName, "{ not json");
        Assert.False(ScreenControlSettings.Enabled);
    }
}
