using System.Text.Json;
using System.Text.Json.Nodes;
using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>
/// The folder fixtures (M-82), sealed with <see cref="ProtocolGoldenTests.ClipFixtureKey"/> under fixed nonces. The Kotlin
/// FolderShareTest opens the PC's answers and the push, and seals the phone's pull to the same text.
/// Set HOMEBASE_UPDATE_GOLDEN=1 to rewrite them after an intentional change.
/// </summary>
public class FolderGoldenTests
{
    public const string FolderFixtureId = "3a4b5c6d7e8f90a1b2c3d4e5f6a7b8c9";
    public const string ListingFixtureId = "5f4e3d2c1b0a99887766554433221100";

    private static byte[] Nonce(int start) => Enumerable.Range(start, ClipCrypto.NonceBytes).Select(i => (byte)i).ToArray();

    public static FolderPage FixturePage() => new(MobileProtocol.Schema, FolderFixtureId, 1764572400000, new[]
    {
        new FolderEntry("", "읽어 보기.txt", 1234, 1764500000000),
        new FolderEntry("2026/11월 회의", "회의록 \"최종\".docx", 52_311, 1764400000000),
        new FolderEntry("2026/11월 회의", "screen.png", 0, 1764300000000),
    }, "1764572400000-3", Skipped: 1);

    public static FolderPullRequest FixturePull() => new(MobileProtocol.Schema, FolderFixtureId, new[]
    {
        new FolderFileRef("", "읽어 보기.txt"),
        new FolderFileRef("2026/11월 회의", "회의록 \"최종\".docx"),
    });

    private static void Golden(string name, JsonNode actual)
    {
        var path = Path.Combine(ProtocolGoldenTests.RepoRoot(), "docs", "mobile-protocol", name);
        if (Environment.GetEnvironmentVariable("HOMEBASE_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(path)), actual), $"{name} drifted:\n{actual}");
    }

    [Fact]
    public void Folder_listing_matches_the_shared_fixture()
    {
        var key = ProtocolGoldenTests.ClipFixtureKey();
        var listing = new FolderListing(MobileProtocol.Schema, new[] { new FolderSummary(FolderFixtureId, "업무 자료") });
        var envelope = FolderMessages.Seal(key, ListingFixtureId, listing, Nonce(0x80));
        Golden("folder-listing.v1.json", JsonSerializer.SerializeToNode(envelope, MobileProtocol.Json)!);
        Assert.Equal(listing.Folders, FolderMessages.Open<FolderListing>(key, envelope)!.Folders);
    }

    [Fact]
    public void Folder_page_matches_the_shared_fixture()
    {
        var key = ProtocolGoldenTests.ClipFixtureKey();
        var page = FixturePage();
        var envelope = FolderMessages.Seal(key, FolderFixtureId, page, Nonce(0x90));
        Golden("folder-page.v1.json", JsonSerializer.SerializeToNode(envelope, MobileProtocol.Json)!);
        var opened = FolderMessages.Open<FolderPage>(key, envelope)!;
        Assert.Equal(page.Entries, opened.Entries);
        Assert.Equal(page.Next, opened.Next);
        Assert.Equal(1, opened.Skipped);
    }

    [Fact]
    public void Folder_pull_and_its_answer_match_the_shared_fixtures()
    {
        var key = ProtocolGoldenTests.ClipFixtureKey();
        var pull = FolderMessages.Seal(key, FolderFixtureId, FixturePull(), Nonce(0xa0));
        Golden("folder-pull.v1.json", JsonSerializer.SerializeToNode(pull, MobileProtocol.Json)!);
        var opened = FolderMessages.Open<FolderPullRequest>(key, pull)!;
        Assert.Equal(FixturePull().Files, opened.Files);
        Assert.Null(FolderMessages.Check(opened, FolderFixtureId));

        var result = FolderMessages.Seal(key, ProtocolGoldenTests.TransferFixtureId,
            new FolderPullResult(MobileProtocol.Schema, ProtocolGoldenTests.TransferFixtureId), Nonce(0xb0));
        Golden("folder-pulled.v1.json", JsonSerializer.SerializeToNode(result, MobileProtocol.Json)!);
    }

    [Fact]
    public void Folder_push_matches_the_shared_fixture()
    {
        var key = ProtocolGoldenTests.ClipFixtureKey();
        var bytes = FolderMessages.PushPlaintext("6f1c0d2e9b8a4c7d", key, new FolderNotice(MobileProtocol.Schema, FolderFixtureId, "업무 자료"), Nonce(0xc0));
        var actual = JsonNode.Parse(bytes)!;
        Golden("push-folder.v1.json", actual);
        Assert.Null(actual["title"]); // an app from before M-82 drops it
        Assert.Equal(FolderProtocol.PushKind, (string?)actual["kind"]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("a/b/c", true)]
    [InlineData("2026/11월 회의", true)]
    [InlineData("/a", false)]
    [InlineData("a/", false)]
    [InlineData("a//b", false)]
    [InlineData("a/../b", false)]
    [InlineData("./a", false)]
    [InlineData("a\b", false)]
    [InlineData("C:", false)]
    [InlineData("a/1/2/3/4/5/6/7/8/9/10/11/12/13/14/15", true)]
    [InlineData("a/1/2/3/4/5/6/7/8/9/10/11/12/13/14/15/16", false)]
    public void Paths_are_checked(string path, bool valid) => Assert.Equal(valid, FolderProtocol.IsValidPath(path));

    [Fact]
    public void A_pull_out_of_bounds_is_refused()
    {
        Assert.Equal(FolderErrors.Invalid, FolderMessages.Check(FixturePull() with { Id = "other" }, FolderFixtureId));
        Assert.Equal(FolderErrors.Invalid, FolderMessages.Check(FixturePull() with { Files = Array.Empty<FolderFileRef>() }, FolderFixtureId));
        Assert.Equal(FolderErrors.Invalid, FolderMessages.Check(FixturePull() with
        {
            Files = Enumerable.Range(0, TransferProtocol.MaxFiles + 1).Select(i => new FolderFileRef("", $"{i}.txt")).ToList(),
        }, FolderFixtureId));
        Assert.Equal(FolderErrors.Invalid, FolderMessages.Check(FixturePull() with
        {
            Files = new[] { new FolderFileRef("", "a.txt"), new FolderFileRef("", "a.txt") },
        }, FolderFixtureId));
        Assert.Equal(FolderErrors.Invalid, FolderMessages.Check(FixturePull() with
        {
            Files = new[] { new FolderFileRef("..", "a.txt") },
        }, FolderFixtureId));
    }
}
