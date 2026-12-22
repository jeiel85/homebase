using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using LocalOpsBot.Updater;
using Xunit;

namespace LocalOpsBot.Tests.Core.Updates;

/// <summary>
/// The administrator step that saves the configuration: the service acts as SYSTEM on what it says, and every program
/// of the user can change the file it is handed over in.
/// </summary>
public sealed class ConfigSaverTests : IDisposable
{
    private const string Token = "123456:ABCDEFGHIJKLMNOPQRSTUVWXYZ_-0123";

    private readonly string _dir = Directory.CreateTempSubdirectory("homebase-config-").FullName;
    private readonly FakeHost _host = new();
    private readonly List<string> _log = [];

    private string ConfigDir => Path.Combine(_dir, "config");
    private string Config => Path.Combine(ConfigDir, "appsettings.json");
    private string Staged => Path.Combine(_dir, "staged.json");

    public ConfigSaverTests()
    {
        Directory.CreateDirectory(ConfigDir);
        File.WriteAllText(Config, "old");
        File.WriteAllText(Staged, "new");
    }

    public void Dispose()
    {
        File.SetAttributes(Config, FileAttributes.Normal);
        Directory.Delete(_dir, recursive: true);
    }

    private ConfigSaver Saver(TimeSpan? pipeTimeout = null) =>
        new(ConfigDir, _host, _log.Add) { PipeTimeout = pipeTimeout ?? TimeSpan.FromSeconds(20) };

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private void AssertNothingChanged()
    {
        Assert.Equal("old", File.ReadAllText(Config));
        Assert.Single(Directory.GetFiles(ConfigDir));
        Assert.Empty(_host.Calls);
        Assert.Contains("FAILED", Assert.Single(_log));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saves_the_configuration_and_restarts_the_service(bool readOnly)
    {
        if (readOnly) File.SetAttributes(Config, FileAttributes.ReadOnly);
        Assert.True(await Saver().SaveAsync(Staged, Sha("new")), string.Join("\n", _log));
        Assert.Equal("new", File.ReadAllText(Config));
        Assert.Single(Directory.GetFiles(ConfigDir)); // no staged copy left
        Assert.Equal(["restart"], _host.Calls);
    }

    [Fact]
    public async Task Makes_the_folder_on_a_first_save()
    {
        var dir = Path.Combine(_dir, "new", "config");
        Assert.True(await new ConfigSaver(dir, _host, _log.Add).SaveAsync(Staged, Sha("new").ToLowerInvariant()));
        Assert.Equal("new", File.ReadAllText(Path.Combine(dir, "appsettings.json")));
    }

    [Fact]
    public async Task Refuses_a_file_swapped_after_the_tray_wrote_it()
    {
        File.WriteAllText(Staged, "evil");
        Assert.False(await Saver().SaveAsync(Staged, Sha("new")));
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("staged.json", null)] // not a full path: relative to wherever it was started
    [InlineData(null, "")]
    [InlineData(null, "abc")]
    [InlineData(null, "not hexadecimal")]
    public async Task Refuses_bad_arguments(string? path, string? sha256)
    {
        Assert.False(await Saver().SaveAsync(path ?? Staged, sha256 ?? Sha("new")));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Refuses_a_file_that_is_gone()
    {
        File.Delete(Staged);
        Assert.False(await Saver().SaveAsync(Staged, Sha("new")));
        AssertNothingChanged();
    }

    [Fact]
    public async Task A_config_in_use_stays_and_leaves_no_copy()
    {
        using (new FileStream(Config, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(await Saver().SaveAsync(Staged, Sha("new")));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Saves_the_token_with_the_configuration()
    {
        Assert.True(await SendAsync(Token + "\n", Sha(Token)), string.Join("\n", _log));
        Assert.Equal(["token " + Token, "restart"], _host.Calls);
        Assert.Equal("new", File.ReadAllText(Config));
        Assert.DoesNotContain(_log, line => line.Contains(Token));
    }

    [Theory]
    [InlineData("654321:ABCDEFGHIJKLMNOPQRSTUVWXYZ_-0123\n", Token)] // someone else's bot
    [InlineData("not a token\n", "not a token")]
    [InlineData(Token, Token)] // cut off
    [InlineData("", "")]
    public async Task Refuses_a_token_the_tray_did_not_send(string sent, string expected)
    {
        Assert.False(await SendAsync(sent, Sha(expected)));
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("Homebase.MobileBridge")]
    [InlineData(@"..\pipe")]
    [InlineData("")]
    public async Task Refuses_a_pipe_that_is_not_the_trays(string name)
    {
        Assert.False(await Saver().SaveAsync(Staged, Sha("new"), name, Sha(Token)));
        AssertNothingChanged();
    }

    [Fact]
    public async Task Does_not_wait_forever_for_the_token()
    {
        Assert.False(await Saver(TimeSpan.FromMilliseconds(200)).SaveAsync(Staged, Sha("new"), Guid.NewGuid().ToString("N"), Sha(Token)));
        AssertNothingChanged();
    }

    [Fact]
    public async Task A_service_that_does_not_restart_fails_only_a_token_save()
    {
        _host.RestartFails = true;
        Assert.True(await Saver().SaveAsync(Staged, Sha("new"))); // saved; the service reads it at its next start
        Assert.False(await SendAsync(Token + "\n", Sha(Token)));
    }

    private async Task<bool> SendAsync(string sent, string tokenSha256)
    {
        var name = Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 512);
        var save = Saver().SaveAsync(Staged, Sha("new"), name, tokenSha256);
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await pipe.WriteAsync(Encoding.ASCII.GetBytes(sent));
        if (!sent.EndsWith('\n')) await pipe.DisposeAsync(); // the tray went away
        return await save.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private sealed class FakeHost : IConfigHost
    {
        public List<string> Calls { get; } = [];
        public bool RestartFails { get; set; }
        public void SaveToken(string token) => Calls.Add("token " + token);
        public void RestartService()
        {
            if (RestartFails) throw new InvalidOperationException("no");
            Calls.Add("restart");
        }
    }
}
