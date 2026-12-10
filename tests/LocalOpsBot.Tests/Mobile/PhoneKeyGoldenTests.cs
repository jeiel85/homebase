using System.Text.Json.Nodes;
using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>
/// <c>phone-keys.v1.json</c> (#168): a phone's group key, which the app computes too (GroupAliases.phoneKey, its
/// PhoneKeyGoldenTest reads the same file). Keys that differ make the app miss the group's alias for that phone.
/// </summary>
public class PhoneKeyGoldenTests
{
    [Fact]
    public void Phone_keys_match_the_shared_fixture()
    {
        var path = Path.Combine(ProtocolGoldenTests.RepoRoot(), "docs", "mobile-protocol", "phone-keys.v1.json");
        var cases = JsonNode.Parse(File.ReadAllText(path))!["cases"]!.AsArray();
        Assert.NotEmpty(cases);
        foreach (var c in cases)
            Assert.Equal((string)c!["key"]!, GroupKeys.PhoneByName((string)c["name"]!, (string?)c["model"]));
    }
}
