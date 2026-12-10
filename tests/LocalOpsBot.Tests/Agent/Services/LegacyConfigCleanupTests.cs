using System.Text.Json.Nodes;
using LocalOpsBot.Agent.Services;
using Xunit;

namespace LocalOpsBot.Tests.Agent.Services;

/// <summary>#159: an older version's Cloudflare Tunnel settings (with its token) leave appsettings.json at startup.</summary>
public sealed class LegacyConfigCleanupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-cfg-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "appsettings.json");

    public LegacyConfigCleanupTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void The_tunnel_section_and_its_token_are_removed_and_the_rest_is_kept()
    {
        File.WriteAllText(File_, """
            {
              // written by v0.66
              "agent": { "machineDisplayName": "거실 PC" },
              "mobile": { "enabled": true, "lan": true, "cloudflare": { "enabled": true, "token": "eyJhIjoi-secret" } },
            }
            """);

        Assert.True(LegacyConfigCleanup.Run(File_));

        var text = File.ReadAllText(File_);
        Assert.DoesNotContain("secret", text);
        Assert.Contains("거실 PC", text);
        var root = JsonNode.Parse(text)!;
        Assert.Null(root["mobile"]!["cloudflare"]);
        Assert.True((bool)root["mobile"]!["lan"]!);
        Assert.Single(Directory.GetFiles(_dir)); // no staged copy left behind
    }

    [Fact]
    public void A_config_without_it_or_a_broken_or_missing_one_is_left_untouched()
    {
        Assert.False(LegacyConfigCleanup.Run(File_));

        const string clean = """{ "mobile": { "enabled": true } }""";
        File.WriteAllText(File_, clean);
        Assert.False(LegacyConfigCleanup.Run(File_));
        Assert.Equal(clean, File.ReadAllText(File_));

        File.WriteAllText(File_, "{ not json");
        Assert.False(LegacyConfigCleanup.Run(File_));
        Assert.Equal("{ not json", File.ReadAllText(File_));
    }
}
