using LocalOpsBot.Updater;
using LocalOpsBot.UpdateSigning;
using Xunit;

namespace LocalOpsBot.Tests.Core.Updates;

/// <summary>The administrator step (Homebase.Updater.exe): what it is handed can have been swapped since the tray checked it.</summary>
public sealed class UpdateInstallerTests : IDisposable
{
    private readonly TestUpdateKey _key = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("homebase-updater-").FullName;
    private readonly FakeHost _host = new();
    private readonly List<string> _log = [];

    private static readonly byte[] NewPackage = TestUpdateKey.Zip(
        ("Agent/Homebase.Agent.exe", "new agent"), ("Agent/Homebase.Updater.exe", "new updater"),
        ("Agent/sub/lib.dll", "new lib"), ("Tray/Homebase.Tray.exe", "new tray"), ("setup.ps1", "not installed"));

    public UpdateInstallerTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Agent"));
        Directory.CreateDirectory(Path.Combine(Root, "Tray"));
        Directory.CreateDirectory(Work);
        File.WriteAllText(Agent, "old agent");
        File.WriteAllText(Updater, "old updater");
        File.WriteAllText(Tray, "old tray");
    }

    private string Root => Path.Combine(_dir, "Homebase");
    private string Work => Path.Combine(_dir, "work");
    private string Agent => Path.Combine(Root, "Agent", "Homebase.Agent.exe");
    private string Updater => Path.Combine(Root, "Agent", "Homebase.Updater.exe");
    private string Tray => Path.Combine(Root, "Tray", "Homebase.Tray.exe");

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private async Task<bool> InstallAsync(byte[] package, string signature)
    {
        var zip = Path.Combine(_dir, "download.zip");
        await File.WriteAllBytesAsync(zip, package);
        await File.WriteAllTextAsync(zip + ".sig", signature);
        var installer = new UpdateInstaller(Root, Work, new Version(1, 0, 0, 0), _key.Trusted, _host, _log.Add) { RetryDelay = TimeSpan.Zero };
        return await installer.InstallAsync(zip, zip + ".sig");
    }

    private void AssertNothingChanged()
    {
        Assert.Equal("old agent", File.ReadAllText(Agent));
        Assert.Equal("old updater", File.ReadAllText(Updater));
        Assert.Equal("old tray", File.ReadAllText(Tray));
        Assert.DoesNotContain("stop", _host.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Work));
    }

    [Fact]
    public async Task Installs_a_signed_newer_package()
    {
        Assert.True(await InstallAsync(NewPackage, _key.Sign("1.0.1", NewPackage)), string.Join("\n", _log));

        Assert.Equal("new agent", File.ReadAllText(Agent));
        Assert.Equal("new updater", File.ReadAllText(Updater));
        Assert.Equal("new tray", File.ReadAllText(Tray));
        Assert.Equal("new lib", File.ReadAllText(Path.Combine(Root, "Agent", "sub", "lib.dll")));
        Assert.False(File.Exists(Path.Combine(Root, "setup.ps1")));
        Assert.Equal(["private", "stop", "start", "tray"], _host.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Work));
    }

    [Fact]
    public async Task Refuses_a_package_without_a_signature()
    {
        Assert.False(await InstallAsync(NewPackage, ""));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Refuses_a_signature_by_another_key()
    {
        using var other = new TestUpdateKey();
        Assert.False(await InstallAsync(NewPackage, other.Sign("1.0.1", NewPackage)));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Refuses_a_package_swapped_after_the_tray_checked_it()
    {
        var swapped = TestUpdateKey.Zip(("Agent/Homebase.Agent.exe", "evil"), ("Agent/Homebase.Updater.exe", "evil"));
        Assert.False(await InstallAsync(swapped, _key.Sign("1.0.1", NewPackage)));
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("1.0.0")] // the installed version
    [InlineData("0.9.9")]
    public async Task Refuses_a_signed_package_that_is_not_newer(string version)
    {
        Assert.False(await InstallAsync(NewPackage, _key.Sign(version, NewPackage)));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Refuses_a_package_that_could_not_update_again()
    {
        var package = TestUpdateKey.Zip(("Agent/Homebase.Agent.exe", "new agent"));
        Assert.False(await InstallAsync(package, _key.Sign("1.0.1", package)));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Starts_the_service_and_the_tray_again_when_copying_fails()
    {
        using (new FileStream(Tray, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(await InstallAsync(NewPackage, _key.Sign("1.0.1", NewPackage)));

        Assert.Equal(["private", "stop", "start", "tray"], _host.Calls);
        // Still the old one, so the same update can be tried again.
        Assert.Equal("old updater", File.ReadAllText(Updater));
        Assert.True(await InstallAsync(NewPackage, _key.Sign("1.0.1", NewPackage)));
    }

    [Fact]
    public async Task Refuses_to_run_twice_at_once()
    {
        using (new FileStream(Path.Combine(Root, "Agent", "updater.lock"), FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.False(await InstallAsync(NewPackage, _key.Sign("1.0.1", NewPackage)));
        AssertNothingChanged();
    }

    private sealed class FakeHost : IUpdateHost
    {
        public List<string> Calls { get; } = [];
        public void CreatePrivateDirectory(string path) { Calls.Add("private"); Directory.CreateDirectory(path); }
        public void StopHomebase(string installRoot) => Calls.Add("stop");
        public void StartService() => Calls.Add("start");
        public void StartTray(string trayExe) => Calls.Add("tray");
    }
}
