using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Tray.Services.Mobile;

/// <summary>
/// The Tray's half of PC folders kept on phones (DECISIONS M-82): reads a folder when a phone asks through the Agent
/// (<c>folder.list</c>) and hands the files a phone pulls to the Agent as an M-65 send for that phone alone
/// (<c>folder.pull</c>). A reading is kept while a phone pages through it and for a minute after; nothing watches the
/// folder in between.
/// </summary>
internal static class FolderService
{
    /// <summary>A reading is used again while asked for within this long (pages, then the pulls that follow).</summary>
    internal static readonly TimeSpan KeepScan = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A file that could not be opened (in use, no rights) is left out of readings for this long. The holds are kept in
    /// <c>folders-holds.json</c>, so a file that is always open (a mail store) is not tried again — and a pull failed for
    /// it — after every restart of the Tray (#143).
    /// </summary>
    internal static readonly TimeSpan HoldUnreadable = TimeSpan.FromHours(1);

    private sealed class Cached(Task<FolderScan> scan, string root)
    {
        public Task<FolderScan> Scan { get; } = scan;
        public string Root { get; } = root;
        public DateTimeOffset UsedAt = DateTimeOffset.UtcNow;
    }

    private static readonly ConcurrentDictionary<string, Cached> Scans = new(StringComparer.Ordinal);

    /// <summary>
    /// Readings a newer one replaced, kept while a phone is still paging through them: a second phone's first page reads the
    /// folder again, and the first phone's next cursor would otherwise start it over (<c>scan_changed</c>, #143).
    /// </summary>
    private static readonly ConcurrentDictionary<string, Cached[]> Earlier = new(StringComparer.Ordinal);

    /// <summary>How many replaced readings of one folder are kept (each phone paging one of them).</summary>
    internal const int KeepEarlier = 2;
    /// <summary>Folder id → keys of files left out until a time.</summary>
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, DateTimeOffset>> Unreadable = new(StringComparer.Ordinal);
    private static readonly object HoldsGate = new();
    private static bool _holdsLoaded;

    /// <summary>Test seam: what sends the files (normally <see cref="FileSender.SendAsync"/>).</summary>
    internal static Func<IReadOnlyList<FileSender.Item>, IReadOnlyList<string>, string, Action<string>, Task<FileSender.Result>>? SendOverride { get; set; }

    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary><c>folder.list</c>: a page of the folder, read now unless a reading of the last minute is at hand.</summary>
    public static async Task<TrayFolderListed> ListAsync(TrayFolderListRequest request)
    {
        if (FolderShares.Find(request.Folder) is not { } folder) return new(request.Id, null, FolderErrors.UnknownFolder);
        var scan = (request.Cursor is { } cursor ? EarlierReading(folder, cursor) : null)
                   ?? await ScanAsync(folder, fresh: request.Cursor is null);
        var (page, error) = FolderScanner.Page(scan, folder.Id, request.Cursor);
        if (request.Cursor is null)
            FolderShares.Note(folder.Id, f => f with { LastAskedAt = Now(), LastError = error });
        return new(request.Id, page, error);
    }

    /// <summary>
    /// <c>folder.pull</c>: checks every file against the last reading (still there, same size and time, inside the folder,
    /// readable now), then starts an M-65 send to the phone and answers with its id as soon as the Agent gave one — the
    /// files go on being written to the Agent after the answer.
    /// </summary>
    public static async Task<TrayFolderPulled> PullAsync(TrayFolderPullRequest request)
    {
        if (FolderShares.Find(request.Folder) is not { } folder || !folder.Phones.Contains(request.Device, StringComparer.Ordinal))
            return new(request.Id, null, FolderErrors.UnknownFolder);
        if (FolderMessages.Check(new FolderPullRequest(MobileProtocol.Schema, folder.Id, request.Files), folder.Id) is { } invalid)
            return new(request.Id, null, invalid);

        var scan = await ScanAsync(folder, fresh: false);
        if (scan.Error is { } scanError) return new(request.Id, null, scanError);
        var items = new List<FileSender.Item>();
        foreach (var file in request.Files)
        {
            var key = FolderScanner.Key(file.Path, file.Name);
            if (!scan.Index.TryGetValue(key, out var entry) || entry.Wait == true) return Changed(request, folder);
            var full = FolderScanner.Resolve(folder.Path, file);
            if (full is null) return Changed(request, folder);
            try
            {
                var info = new FileInfo(full);
                if (info.Length != entry.Size || new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds() != entry.Mtime)
                    return Changed(request, folder);
                // In use for writing (or not ours to read): leave it out for a while so the rest of the folder goes on.
                using (new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                items.Add(new FileSender.Item(file.Name, entry.Size, FileSender.MimeOf(file.Name),
                    () => new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024, useAsync: true)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Hold(folder.Id, key, Now() + HoldUnreadable);
                TrayLog.Warn("Folders", $"A file of '{folder.Label}' could not be opened and is left out for now: {ex.GetType().Name}");
                return Changed(request, folder);
            }
        }

        var begun = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var targets = new[] { ClipTargetKeys.Device(request.Device) };
        var send = SendOverride is { } over
            ? over(items, targets, folder.Id, id => begun.TrySetResult(id))
            : FileSender.SendAsync(items, targets, folder: folder.Id, onCreated: id => begun.TrySetResult(id));
        _ = send.ContinueWith(t =>
        {
            var result = t.IsCompletedSuccessfully ? t.Result : new FileSender.Result(null, "failed");
            if (result.Error is { } error)
            {
                begun.TrySetException(new IOException(error));
                TrayLog.Warn("Folders", $"Sending {items.Count} file(s) of '{folder.Label}' failed: {error}");
                FolderShares.Note(folder.Id, f => f with { LastError = error });
            }
            else
            {
                FolderShares.Note(folder.Id, f => f with { LastSentAt = Now(), LastSentFiles = items.Count, LastError = null });
            }
        }, TaskScheduler.Default);

        try { return new(request.Id, await begun.Task, null); }
        catch (IOException ex) { return new(request.Id, null, ex.Message is "agent" or "failed" or "unreadable" ? "failed" : ex.Message); }
    }

    private static TrayFolderPulled Changed(TrayFolderPullRequest request, FolderShare folder)
    {
        Scans.TryRemove(folder.Id, out _);
        return new(request.Id, null, FolderErrors.ScanChanged);
    }

    /// <summary>
    /// The folder's reading: the one at hand when it was used within <see cref="KeepScan"/> and is of the same path
    /// (a first page asks <paramref name="fresh"/>: a reading older than a few seconds is read again), else a new one.
    /// </summary>
    private static async Task<FolderScan> ScanAsync(FolderShare folder, bool fresh)
    {
        var now = Now();
        LoadHolds();
        if (Scans.TryGetValue(folder.Id, out var cached) && cached.Root == folder.Path && now - cached.UsedAt <= KeepScan
            && !(fresh && cached.Scan.IsCompleted && now - DateTimeOffset.FromUnixTimeMilliseconds(cached.Scan.Result.Id) > TimeSpan.FromSeconds(5)))
        {
            cached.UsedAt = now;
            return await cached.Scan;
        }
        var exclude = Unreadable.TryGetValue(folder.Id, out var held)
            ? held.Where(kv => kv.Value > now).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
            : null;
        if (held is not null && held.Any(kv => kv.Value <= now))
        {
            foreach (var gone in held.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) held.TryRemove(gone, out _);
            SaveHolds();
        }
        var path = folder.Path;
        var next = new Cached(Task.Run(() => FolderScanner.Scan(path, now, exclude)), path) { UsedAt = now };
        if (Scans.TryGetValue(folder.Id, out var replaced) && replaced.Scan.IsCompletedSuccessfully && replaced.Scan.Result.Error is null)
            Earlier.AddOrUpdate(folder.Id, _ => [replaced],
                (_, kept) => kept.Where(k => now - k.UsedAt <= KeepScan).Append(replaced).TakeLast(KeepEarlier).ToArray());
        Scans[folder.Id] = next;
        return await next.Scan;
    }

    /// <summary>
    /// The replaced reading <paramref name="cursor"/> pages through, when it is still kept (used within <see cref="KeepScan"/>,
    /// same path); null to use the current one.
    /// </summary>
    private static FolderScan? EarlierReading(FolderShare folder, string cursor)
    {
        var dash = cursor.IndexOf('-');
        if (dash <= 0 || !long.TryParse(cursor.AsSpan(0, dash), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var scanId)) return null;
        if (!Earlier.TryGetValue(folder.Id, out var kept)) return null;
        var now = Now();
        foreach (var k in kept)
        {
            if (k.Root != folder.Path || now - k.UsedAt > KeepScan || !k.Scan.IsCompletedSuccessfully || k.Scan.Result.Id != scanId) continue;
            k.UsedAt = now;
            return k.Scan.Result;
        }
        return null;
    }

    private sealed record StoredHolds(Dictionary<string, Dictionary<string, DateTimeOffset>>? Folders);

    private static string HoldsPath => FolderShares.BesidePath("holds");

    private static void Hold(string folderId, string key, DateTimeOffset until)
    {
        LoadHolds();
        Unreadable.GetOrAdd(folderId, _ => new(StringComparer.Ordinal))[key] = until;
        SaveHolds();
    }

    /// <summary>The holds a previous run of the Tray left, those still running, once.</summary>
    private static void LoadHolds()
    {
        lock (HoldsGate)
        {
            if (_holdsLoaded) return;
            _holdsLoaded = true;
            try
            {
                if (!File.Exists(HoldsPath)) return;
                var stored = JsonSerializer.Deserialize<StoredHolds>(File.ReadAllText(HoldsPath), MobileProtocol.Json);
                var now = Now();
                var dropped = false;
                foreach (var (folderId, keys) in stored?.Folders ?? new())
                {
                    if (keys is null || FolderShares.Find(folderId) is null)
                    {
                        dropped = true;
                        continue;
                    }
                    var held = Unreadable.GetOrAdd(folderId, _ => new(StringComparer.Ordinal));
                    // Never longer than one hold from now: a clock set back must not keep a file out for days.
                    foreach (var (key, until) in keys)
                    {
                        if (until > now) held.TryAdd(key, until <= now + HoldUnreadable ? until : now + HoldUnreadable);
                        else dropped = true;
                    }
                }
                if (dropped) SaveHolds();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Only a convenience: the files are tried again, and held again if they still can't be opened.
                TrayLog.Warn("Folders", $"Could not read the held-back files: {ex.GetType().Name}");
            }
        }
    }

    private static void SaveHolds()
    {
        lock (HoldsGate)
        {
            try
            {
                var folders = Unreadable.Where(kv => !kv.Value.IsEmpty)
                    .ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal), StringComparer.Ordinal);
                if (folders.Count == 0)
                {
                    if (File.Exists(HoldsPath)) File.Delete(HoldsPath);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(HoldsPath)!);
                var tmp = HoldsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new StoredHolds(folders), MobileProtocol.Json));
                File.Move(tmp, HoldsPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TrayLog.Warn("Folders", $"Could not keep the held-back files: {ex.GetType().Name}");
            }
        }
    }

    /// <summary>Forgets readings and holds (a folder removed or its path changed; tests).</summary>
    internal static void Reset()
    {
        Scans.Clear();
        Earlier.Clear();
        Unreadable.Clear();
        lock (HoldsGate) _holdsLoaded = true;
        SaveHolds();
    }

    /// <summary>Forgets what this run knows, as a restart of the Tray does (tests): the held-back files are read again.</summary>
    internal static void ForgetForRestart()
    {
        Scans.Clear();
        Earlier.Clear();
        Unreadable.Clear();
        lock (HoldsGate) _holdsLoaded = false;
    }
}
