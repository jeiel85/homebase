using System.Net;
using System.Text;
using LocalOpsBot.Core.Commands;
using LocalOpsBot.Core.Updates;
using LocalOpsBot.Tests.Fakes;
using Xunit;

namespace LocalOpsBot.Tests.Core.Updates;

public sealed class UpdateServiceTests
{
    private static UpdateService CreateService(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler));

    private static string ReleasesJson(string tag, params (string name, string url)[] assets)
    {
        var assetJson = string.Join(",", assets.Select(a =>
            $"{{\"name\":\"{a.name}\",\"browser_download_url\":\"{a.url}\"}}"));
        return $"[{{\"tag_name\":\"{tag}\",\"draft\":false,\"prerelease\":false," +
               $"\"body\":\"notes\",\"published_at\":\"2026-01-01T00:00:00Z\",\"assets\":[{assetJson}]}}]";
    }

    [Fact]
    public async Task CheckForUpdate_PicksSetupZip_EvenWhenOtherZipsPresent()
    {
        // Agent.zip is listed first — the old "first .zip wins" logic would have grabbed
        // the wrong asset. The fix must pin to Homebase-Setup.zip regardless of order.
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, ReleasesJson("v99.0.0",
            ("LocalOpsBot-Agent.zip", "http://x/agent.zip"),
            ("Homebase-Setup.zip", "http://x/setup.zip"),
            ("Homebase-Setup.zip.sig", "http://x/setup.sig")));

        var info = await CreateService(handler).CheckForUpdateAsync(CancellationToken.None);

        Assert.NotNull(info);
        Assert.Equal("http://x/setup.zip", info!.DownloadUrl);
        Assert.Equal("http://x/setup.sig", info.SignatureUrl);
    }

    private static readonly byte[] Package = Encoding.UTF8.GetBytes("fake-zip-content");
    private static readonly UpdateInfo Release = new(new Version(99, 0, 0), "http://x/setup.zip", "http://x/setup.sig", "", DateTimeOffset.Now);

    private static async Task<UpdateCheckException> DownloadFailsAsync(FakeHttpMessageHandler handler, TestUpdateKey trusted, UpdateInfo info)
    {
        var service = new UpdateService(new HttpClient(handler), trusted.Trusted);
        var ex = await Assert.ThrowsAsync<UpdateCheckException>(() => service.DownloadUpdateAsync(info, null, CancellationToken.None));
        Assert.Equal(UpdateCheckErrorKind.Integrity, ex.Kind);
        return ex;
    }

    [Fact]
    public async Task Download_SignedPackage_ReturnsItWithItsSignature()
    {
        using var key = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, key.Sign("99.0.0", Package));
        handler.QueueContent(HttpStatusCode.OK, new ByteArrayContent(Package));

        var update = await new UpdateService(new HttpClient(handler), key.Trusted).DownloadUpdateAsync(Release, null, CancellationToken.None);

        Assert.Equal(Package, await File.ReadAllBytesAsync(update.Path));
        Assert.Equal(key.Sign("99.0.0", Package).Split("signature=")[0], (await File.ReadAllTextAsync(update.SignaturePath)).Split("signature=")[0]);
        File.Delete(update.Path);
        File.Delete(update.SignaturePath);
    }

    // The published .sha256 says nothing about who made the package, so it no longer counts.
    [Fact]
    public async Task Download_NoSignature_IsRefused_WithoutDownloading()
    {
        using var key = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, ReleasesJson("v99.0.0",
            ("Homebase-Setup.zip", "http://x/setup.zip"), ("Homebase-Setup.zip.sha256", "http://x/setup.sha")));
        var info = await CreateService(handler).CheckForUpdateAsync(CancellationToken.None);
        Assert.Null(info!.SignatureUrl);

        await DownloadFailsAsync(handler, key, info);

        Assert.Single(handler.Requests); // only the check itself
    }

    [Fact]
    public async Task Download_SignedByAnotherKey_IsRefused_WithoutDownloadingThePackage()
    {
        using var key = new TestUpdateKey();
        using var attacker = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, attacker.Sign("99.0.0", Package));

        await DownloadFailsAsync(handler, key, Release);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Download_OldSignedPackageUnderANewVersion_IsRefused()
    {
        using var key = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, key.Sign("1.0.0", Package));

        var ex = await DownloadFailsAsync(handler, key, Release);

        Assert.Contains("v1.0.0", ex.Message);
    }

    [Theory]
    [InlineData("fake-zip-contenT")] // same size
    [InlineData("fake-zip-content and more")]
    [InlineData("fake")]
    public async Task Download_AnotherPackage_IsRefused_AndDeleted(string content)
    {
        using var key = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, key.Sign("99.0.0", Package));
        handler.QueueContent(HttpStatusCode.OK, new ByteArrayContent(Encoding.UTF8.GetBytes(content)));

        Directory.CreateDirectory(UpdateService.DownloadFolder);
        var before = Directory.GetFiles(UpdateService.DownloadFolder);

        await DownloadFailsAsync(handler, key, Release);

        Assert.Empty(Directory.GetFiles(UpdateService.DownloadFolder).Except(before));
    }

    [Fact]
    public async Task Download_SignatureNotFound_IsRefused()
    {
        using var key = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.NotFound, "");

        await DownloadFailsAsync(handler, key, Release);
    }

    // The Telegram path, with the keys and code the service uses.
    [Fact]
    public async Task UpdateCommand_ReportsAnUnsignedRelease_AndInstallsNothing()
    {
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, ReleasesJson("v99.0.0",
            ("Homebase-Setup.zip", "http://x/setup.zip"), ("Homebase-Setup.zip.sha256", "http://x/setup.sha")));

        var result = await RunUpdateCommandAsync(CreateService(handler));

        Assert.Contains("no signature", result.Error);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UpdateCommand_ReportsAWrongSignature_AndInstallsNothing()
    {
        using var attacker = new TestUpdateKey();
        var handler = new FakeHttpMessageHandler();
        handler.QueueResponse(HttpStatusCode.OK, ReleasesJson("v99.0.0",
            ("Homebase-Setup.zip", "http://x/setup.zip"), ("Homebase-Setup.zip.sig", "http://x/setup.sig")));
        handler.QueueResponse(HttpStatusCode.OK, attacker.Sign("99.0.0", Package));

        var result = await RunUpdateCommandAsync(CreateService(handler));

        Assert.Contains("not signed with a key", result.Error);
        Assert.Equal(2, handler.Requests.Count); // the check and the signature, never the package
    }

    private static Task<CommandResult> RunUpdateCommandAsync(UpdateService service) =>
        new UpdateCommandHandler(service).HandleAsync(new BotCommand("update", [], 1, null, "/update", DateTimeOffset.UtcNow), CancellationToken.None);

    [Theory]
    [InlineData("Agent", false)]
    [InlineData("Tray", true)]
    public void Apply_RunsTheInstalledUpdater_NotPowerShell(string app, bool elevate)
    {
        var psi = UpdateService.BuildApplyStartInfo(new DownloadedUpdate(@"C:\Temp\a b.zip", @"C:\Temp\a b.zip.sig"), elevate, $@"D:\Apps\Homebase\{app}\");

        Assert.Equal(@"D:\Apps\Homebase\Agent\Homebase.Updater.exe", psi.FileName);
        Assert.Equal(elevate ? "runas" : "", psi.Verb);
        Assert.Equal(["apply", @"C:\Temp\a b.zip", @"C:\Temp\a b.zip.sig"], psi.ArgumentList);
    }

    [Fact]
    public void Apply_WithoutTheUpdater_SaysToInstallAgain()
    {
        // Next to the test assembly there is no ..\Agent\Homebase.Updater.exe; there is no fallback to PowerShell.
        var ex = Assert.Throws<FileNotFoundException>(() => CreateService(new FakeHttpMessageHandler()).ApplyUpdate(new DownloadedUpdate("a", "b")));
        Assert.Contains("Homebase-Setup.exe", ex.Message);
    }
}
