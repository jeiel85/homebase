using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LocalOpsBot.Core.Push;
using LocalOpsBot.Tests.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Push;

/// <summary>
/// <c>categories.v1.json</c> (#58): the notification kinds this PC sends, each with a switch in the phone app (its
/// NotificationCategoriesGoldenTest reads the same file). A kind missing there could not be turned off on the phone.
/// </summary>
public class NotificationCategoriesGoldenTests
{
    [Fact]
    public void Every_category_in_the_source_is_in_the_shared_list()
    {
        var root = ProtocolGoldenTests.RepoRoot();
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "docs", "mobile-protocol", "categories.v1.json")))!;
        var listed = fixture["categories"]!.AsArray().Concat(fixture["withoutSwitch"]!.AsArray()).Select(n => (string)n!).ToHashSet();
        Assert.All(listed, c => Assert.True(PushCategories.IsValid(c)));

        // The category follows the id: new AlertEvent(Guid…, "x", …), new OutboundNotification(Guid.NewGuid(), "x", …).
        var literal = new Regex(""""new (?:AlertEvent|OutboundNotification)\(\s*Guid\.NewGuid\(\)(?:\.ToString\("N"\))?,\s*(\$?)"([^"]+)","""");
        var used = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => literal.Matches(File.ReadAllText(f)))
            .SelectMany(m => m.Groups[1].Value == "$" ? Expand(m.Groups[2].Value) : [m.Groups[2].Value])
            .ToHashSet();
        Assert.Superset(new HashSet<string> { "event_log", "advisor", "boot", "test", "process_watch", "http_monitor" }, used);
        Assert.Empty(used.Except(listed));
    }

    private static string[] Expand(string template) => template switch
    {
        "{type}_watch" => ["process_watch", "service_watch"],
        "{type}_monitor" => ["http_monitor", "port_monitor"],
        _ => [template], // unknown: fails the test, so it gets looked at
    };
}
