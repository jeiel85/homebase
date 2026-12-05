using System.Diagnostics;
using System.IO;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Tray.Services.Mobile;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// The Tray's half of PC folders kept on phones (DECISIONS M-82): what a reading leaves out, pages and cursors, paths that
/// can't lead out of the folder, and the checks before a pull is sent.
/// </summary>
[Collection("FolderShares")]
public class FolderScannerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-scan-" + Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _old = DateTimeOffset.UtcNow.AddHours(-1);

    public FolderScannerTests()
    {
        Directory.CreateDirectory(_dir);
        FolderShares.PathOverride = Path.Combine(_dir, "..", Path.GetFileName(_dir) + "-folders.json");
        FolderService.Reset();
        FolderService.Now = () => DateTimeOffset.UtcNow;
    }

    private string Write(string relative, string text = "abc", DateTimeOffset? at = null)
    {
        var path = Path.Combine(_dir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, (at ?? _old).UtcDateTime);
        return path;
    }

    [Fact]
    public void A_reading_leaves_out_hidden_system_and_own_bits_and_marks_files_still_being_written()
    {
        Write("a.txt");
        Write("sub/깊은/b.txt");
        File.SetAttributes(Write("hidden.txt"), FileAttributes.Hidden);
        Write("desktop.ini");
        Write("Thumbs.db");
        Write("~$보고서.docx");
        Write("fresh.txt", at: DateTimeOffset.UtcNow);
        var hiddenDir = Path.Combine(_dir, ".git");
        Directory.CreateDirectory(hiddenDir);
        File.SetAttributes(hiddenDir, FileAttributes.Hidden | FileAttributes.Directory);
        Write(".git/config");

        var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);

        Assert.Null(scan.Error);
        Assert.False(scan.Partial);
        // A file written moments ago is there, but to wait for — never taken for deleted (Codex review on #142).
        Assert.Equal(new[] { ("", "a.txt", (bool?)null), ("", "fresh.txt", true), ("sub/깊은", "b.txt", null) },
            scan.Entries.Select(e => (e.Path, e.Name, e.Wait)));
        var a = scan.Entries[0];
        Assert.Equal(3, a.Size);
        Assert.Equal(_old.ToUnixTimeMilliseconds() / 1000, a.Mtime / 1000);
    }

    [Fact]
    public void Names_that_start_with_a_dot_are_left_out_at_every_depth()
    {
        // An app's own data beside the files it keeps (a photo archiver's .moa: databases, thumbnails), not marked hidden.
        Write("모아_파일목록.json");
        Write(".moa/archive.sqlite");
        Write(".moa/thumbs/06e0.jpg");
        Write("박결의/2025-10/알림장_01.jpg");
        Write("박결의/2025-10/.nomedia");
        Write("박결의/.cache/x.jpg");
        Write(".DS_Store");

        var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);

        Assert.Null(scan.Error);
        Assert.Equal(new[] { ("", "모아_파일목록.json"), ("박결의/2025-10", "알림장_01.jpg") },
            scan.Entries.Select(e => (e.Path, e.Name)));
    }

    [Fact]
    public void A_junction_inside_the_folder_is_not_followed()
    {
        var outside = Path.Combine(Path.GetTempPath(), "hb-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(outside, "secret.txt"), _old.UtcDateTime);
        try
        {
            using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(_dir, "link")}\" \"{outside}\"")
                   { CreateNoWindow = true, UseShellExecute = false })!)
                mklink.WaitForExit();
            Assert.True(Directory.Exists(Path.Combine(_dir, "link")));
            Write("a.txt");

            var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);
            Assert.Equal(new[] { "a.txt" }, scan.Entries.Select(e => e.Name));
            Assert.Null(FolderScanner.Resolve(_dir, new FolderFileRef("link", "secret.txt")));
        }
        finally
        {
            try { Directory.Delete(Path.Combine(_dir, "link")); } catch (IOException) { }
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void A_file_only_in_the_cloud_is_listed_like_any_other()
    {
        // OneDrive's "free up space" leaves a placeholder marked offline: left out, a phone would take it for deleted (#145).
        File.SetAttributes(Write("online-only.jpg"), FileAttributes.Offline);
        Write("here.jpg");

        var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);

        Assert.Equal(new[] { ("here.jpg", (bool?)null), ("online-only.jpg", (bool?)null) }, scan.Entries.Select(e => (e.Name, e.Wait)));
    }

    [Fact]
    public async Task A_file_only_in_the_cloud_is_pulled()
    {
        File.SetAttributes(Write("online-only.jpg"), FileAttributes.Offline);
        var folder = Offer("phone-1");
        FakeSend();
        lock (Sent) Sent.Clear();
        await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));

        var pulled = await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-1",
            [new FolderFileRef("", "online-only.jpg")]));
        Assert.Null(pulled.Error); // reading it has OneDrive download it first, as kept folders always did
        Assert.Single(Sent);
    }

    [Fact]
    public void A_reparse_point_that_is_not_a_link_is_read_like_any_other()
    {
        // Only junctions and symbolic links lead elsewhere; a plain folder or file is never taken for one.
        Assert.False(FolderScanner.IsLink(new DirectoryInfo(_dir)));
        Assert.False(FolderScanner.IsLink(new FileInfo(Write("a.txt"))));
    }

    [Fact]
    public void Files_too_large_for_a_transfer_are_counted_not_listed()
    {
        var big = Write("big.mkv");
        using (var stream = new FileStream(big, FileMode.Open)) stream.SetLength(TransferProtocol.MaxFileBytes + 1);
        File.SetLastWriteTimeUtc(big, _old.UtcDateTime);
        Write("small.txt");

        var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);
        Assert.Equal(new[] { "small.txt" }, scan.Entries.Select(e => e.Name));
        Assert.Equal(1, scan.Skipped);
        Assert.Equal(1, FolderScanner.Page(scan, "f", null).Page!.Skipped);
    }

    [Fact]
    public void A_folder_that_is_gone_or_too_big_says_so()
    {
        Assert.Equal(FolderErrors.Unavailable, FolderScanner.Scan(Path.Combine(_dir, "nope"), DateTimeOffset.UtcNow).Error);
        for (var i = 0; i < 4; i++) Write($"{i}.txt");
        Assert.Equal(FolderErrors.TooMany, FolderScanner.Scan(_dir, DateTimeOffset.UtcNow, maxEntries: 3).Error);
    }

    [Fact]
    public void Pages_follow_their_cursor_and_a_cursor_of_another_reading_starts_over()
    {
        var entries = Enumerable.Range(0, FolderProtocol.MaxPageEntries + 10)
            .Select(i => new FolderEntry("", $"{i:D5}.txt", 1, 0)).ToList();
        var scan = new FolderScan(1764572400000, entries, 0);

        var (first, error) = FolderScanner.Page(scan, "f", null);
        Assert.Null(error);
        Assert.Equal($"1764572400000-{first!.Entries.Count}", first.Next);
        var seen = first.Entries.ToList();
        for (var next = first.Next; next is not null;)
        {
            var (page, pageError) = FolderScanner.Page(scan, "f", next);
            Assert.Null(pageError);
            Assert.InRange(page!.Entries.Count, 1, FolderProtocol.MaxPageEntries);
            seen.AddRange(page.Entries);
            next = page.Next;
        }
        Assert.Equal(entries, seen);

        Assert.Equal(FolderErrors.ScanChanged, FolderScanner.Page(scan, "f", "1764572399999-5").Error);
        Assert.Equal(FolderErrors.Invalid, FolderScanner.Page(scan, "f", "abc").Error);
        Assert.Equal(FolderErrors.Invalid, FolderScanner.Page(scan, "f", "1764572400000-99999").Error);
    }

    [Fact]
    public void Long_non_ascii_names_make_smaller_pages_that_fit_the_bridge()
    {
        var name = new string('가', 200) + ".txt";
        var entries = Enumerable.Range(0, 3000).Select(i => new FolderEntry(new string('나', 100), $"{i}{name}", 1, 0)).ToList();
        var (page, _) = FolderScanner.Page(new FolderScan(1, entries, 0), "f", null);
        Assert.InRange(page!.Entries.Count, 1, 2999);
        var json = System.Text.Json.JsonSerializer.Serialize(page, MobileProtocol.Json);
        Assert.True(json.Length < MobileBridge.MaxFrameBytes - 4096, $"{json.Length} bytes");
    }

    [Fact]
    public void Resolve_keeps_inside_the_folder()
    {
        Write("sub/a.txt");
        Assert.Equal(Path.Combine(_dir, "sub", "a.txt"), FolderScanner.Resolve(_dir, new FolderFileRef("sub", "a.txt")));
        Assert.Null(FolderScanner.Resolve(_dir, new FolderFileRef("..", "a.txt")));
        Assert.Null(FolderScanner.Resolve(_dir, new FolderFileRef("sub", "..")));
        Assert.Null(FolderScanner.Resolve(_dir, new FolderFileRef("sub", "missing.txt")));
    }

    private FolderShare Offer(params string[] phones) => FolderShares.Add(_dir, phones)!;

    private static readonly List<(IReadOnlyList<FileSender.Item> Items, IReadOnlyList<string> Targets, string Folder)> Sent = new();

    private static void FakeSend(string? error = null) => FolderService.SendOverride = (items, targets, folder, created) =>
    {
        lock (Sent) Sent.Add((items, targets, folder));
        if (error is not null) return Task.FromResult(new FileSender.Result(null, error));
        created("0c1d2e3f405162738495a6b7c8d9eafb");
        return Task.FromResult(new FileSender.Result("0c1d2e3f405162738495a6b7c8d9eafb", null));
    };

    [Fact]
    public async Task A_pull_of_listed_files_sends_them_to_that_phone_alone()
    {
        Write("a.txt");
        Write("sub/b.txt", "hello");
        var folder = Offer("phone-1", "phone-2");
        FakeSend();
        lock (Sent) Sent.Clear();

        var listed = await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));
        Assert.Equal(2, listed.Page!.Entries.Count);
        var pulled = await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-1",
            [new FolderFileRef("sub", "b.txt"), new FolderFileRef("", "a.txt")]));

        Assert.Equal(("r2", "0c1d2e3f405162738495a6b7c8d9eafb", (string?)null), (pulled.Id, pulled.Transfer, pulled.Error));
        var (items, targets, sentFolder) = Assert.Single(Sent);
        Assert.Equal(new[] { "b.txt", "a.txt" }, items.Select(i => i.Name)); // in the order asked
        Assert.Equal(new[] { 5L, 3L }, items.Select(i => i.Size));
        Assert.Equal(new[] { ClipTargetKeys.Device("phone-1") }, targets);
        Assert.Equal(folder.Id, sentFolder);
        await using (var read = items[0].Open()) Assert.Equal(5, read.Length);
    }

    [Fact]
    public async Task A_pull_of_a_file_changed_since_the_listing_or_by_another_phone_is_refused()
    {
        var path = Write("a.txt");
        var folder = Offer("phone-1");
        FakeSend();
        await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));

        Assert.Equal(FolderErrors.UnknownFolder,
            (await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-9", [new FolderFileRef("", "a.txt")]))).Error);

        // Changed after the listing the phone holds: it lists again (and then gets the new one).
        File.WriteAllText(path, "longer now");
        File.SetLastWriteTimeUtc(path, _old.UtcDateTime);
        Assert.Equal(FolderErrors.ScanChanged,
            (await FolderService.PullAsync(new TrayFolderPullRequest("r3", folder.Id, "phone-1", [new FolderFileRef("", "a.txt")]))).Error);
        Assert.Equal(FolderErrors.ScanChanged,
            (await FolderService.PullAsync(new TrayFolderPullRequest("r4", folder.Id, "phone-1", [new FolderFileRef("", "nope.txt")]))).Error);
    }

    [Fact]
    public async Task A_file_open_for_writing_is_left_out_for_a_while_so_the_rest_goes_on()
    {
        var busy = Write("busy.txt");
        Write("ok.txt");
        var folder = Offer("phone-1");
        FakeSend();
        await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));

        using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var pulled = await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-1",
                [new FolderFileRef("", "busy.txt"), new FolderFileRef("", "ok.txt")]));
            Assert.Equal(FolderErrors.ScanChanged, pulled.Error);
        }
        // The phone lists again: the busy file is there to wait for (not to fetch, not deleted), the other one is ready.
        var listed = await FolderService.ListAsync(new TrayFolderListRequest("r3", folder.Id, null));
        Assert.Equal(new[] { ("busy.txt", (bool?)true), ("ok.txt", null) }, listed.Page!.Entries.Select(e => (e.Name, e.Wait)));
        // …and a pull of it is refused until it can be read.
        Assert.Equal(FolderErrors.ScanChanged,
            (await FolderService.PullAsync(new TrayFolderPullRequest("r4", folder.Id, "phone-1", [new FolderFileRef("", "busy.txt")]))).Error);
    }

    [Fact]
    public async Task A_second_phone_reading_the_folder_does_not_start_the_first_one_over()
    {
        // Enough long names for two pages.
        var sub = new string('가', 60);
        for (var i = 0; i < 700; i++) Write($"{sub}/{i:D4}{new string('나', 96)}.txt", "x");
        var folder = Offer("phone-1", "phone-2");
        var t0 = DateTimeOffset.UtcNow;
        FolderService.Now = () => t0;

        var first = await FolderService.ListAsync(new TrayFolderListRequest("a1", folder.Id, null));
        Assert.NotNull(first.Page!.Next);

        FolderService.Now = () => t0.AddSeconds(10); // the other phone's first page reads the folder again
        var other = await FolderService.ListAsync(new TrayFolderListRequest("b1", folder.Id, null));
        Assert.NotEqual(first.Page.ScannedAt, other.Page!.ScannedAt);

        // Before #143 this was scan_changed, and the first phone started over (at most three times).
        var rest = await FolderService.ListAsync(new TrayFolderListRequest("a2", folder.Id, first.Page.Next));
        Assert.Null(rest.Error);
        Assert.Equal(first.Page.ScannedAt, rest.Page!.ScannedAt);
        Assert.Equal(700, first.Page.Entries.Count + rest.Page.Entries.Count);

        // A reading kept past its minute is gone: that cursor starts over, as before.
        FolderService.Now = () => t0.AddSeconds(10) + FolderService.KeepScan + TimeSpan.FromSeconds(1);
        Assert.Equal(FolderErrors.ScanChanged,
            (await FolderService.ListAsync(new TrayFolderListRequest("a3", folder.Id, first.Page.Next))).Error);
    }

    [Fact]
    public async Task A_file_left_out_for_a_while_stays_out_after_the_Tray_restarts_until_its_hour_is_up()
    {
        var busy = Write("busy.pst");
        Write("ok.txt");
        var folder = Offer("phone-1");
        FakeSend();
        await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));
        using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-1", [new FolderFileRef("", "busy.pst")]));

        FolderService.ForgetForRestart(); // #143: before, the hold was only in memory
        var listed = await FolderService.ListAsync(new TrayFolderListRequest("r3", folder.Id, null));
        Assert.Equal(new[] { ("busy.pst", (bool?)true), ("ok.txt", null) }, listed.Page!.Entries.Select(e => (e.Name, e.Wait)));

        var later = DateTimeOffset.UtcNow + FolderService.HoldUnreadable + TimeSpan.FromMinutes(1);
        FolderService.Now = () => later;
        FolderService.ForgetForRestart();
        listed = await FolderService.ListAsync(new TrayFolderListRequest("r4", folder.Id, null));
        Assert.Equal(new[] { ("busy.pst", (bool?)null), ("ok.txt", null) }, listed.Page!.Entries.Select(e => (e.Name, e.Wait)));
        Assert.False(File.Exists(FolderShares.BesidePath("holds"))); // nothing held any more
    }

    [Fact]
    public void A_sub_folder_that_cant_be_read_makes_the_listing_partial()
    {
        Write("a.txt");
        Write("locked/b.txt");
        var locked = Path.Combine(_dir, "locked");
        var user = Environment.UserDomainName + "\\" + Environment.UserName;
        Icacls($"\"{locked}\" /deny \"{user}\":(RX)");
        try
        {
            var scan = FolderScanner.Scan(_dir, DateTimeOffset.UtcNow);
            Assert.Null(scan.Error);
            Assert.True(scan.Partial);
            Assert.Equal(new[] { "a.txt" }, scan.Entries.Select(e => e.Name));
            Assert.True(FolderScanner.Page(scan, "f", null).Page!.Partial);
        }
        finally
        {
            Icacls($"\"{locked}\" /remove:d \"{user}\"");
        }
    }

    private static void Icacls(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("icacls.exe", args) { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
    }

    [Fact]
    public async Task A_send_that_fails_to_begin_answers_the_error()
    {
        Write("a.txt");
        var folder = Offer("phone-1");
        FakeSend(TransferErrors.NoSpace);
        await FolderService.ListAsync(new TrayFolderListRequest("r1", folder.Id, null));
        var pulled = await FolderService.PullAsync(new TrayFolderPullRequest("r2", folder.Id, "phone-1", [new FolderFileRef("", "a.txt")]));
        Assert.Equal((null, TransferErrors.NoSpace), (pulled.Transfer, pulled.Error));
    }

    [Fact]
    public void The_agent_hears_ids_labels_and_phones_never_the_path()
    {
        var folder = Offer("phone-1");
        Assert.Null(FolderShares.Add(_dir, []));
        var payload = System.Text.Json.JsonSerializer.Serialize(FolderShares.Payload(), MobileProtocol.Json);
        Assert.Contains(folder.Id, payload);
        Assert.DoesNotContain(Path.GetFileName(Path.GetDirectoryName(_dir)!) + "\\\\", payload);
        Assert.DoesNotContain("\"path\"", payload);
        Assert.Equal(new[] { "phone-2" }, FolderShares.SetPhones(folder.Id, ["phone-1", "phone-2"]));
    }

    public void Dispose()
    {
        FolderService.SendOverride = null;
        FolderService.Reset();
        try { File.Delete(FolderShares.PathOverride!); } catch (IOException) { }
        FolderShares.PathOverride = null;
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
