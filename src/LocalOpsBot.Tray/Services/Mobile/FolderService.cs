using System.Collections.Concurrent;
using System.IO;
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

    /// <summary>A file that could not be opened (in use, no rights) is left out of readings for this long.</summary>
    internal static readonly TimeSpan HoldUnreadable = TimeSpan.FromHours(1);

    private sealed class Cached(Task<FolderScan> scan, string root)
    {
        public Task<FolderScan> Scan { get; } = scan;
        public string Root { get; } = root;
        public DateTimeOffset UsedAt = DateTimeOffset.UtcNow;
    }

    private static readonly ConcurrentDictionary<string, Cached> Scans = new(StringComparer.Ordinal);
    /// <summary>Folder id → keys of files left out until a time.</summary>
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, DateTimeOffset>> Unreadable = new(StringComparer.Ordinal);

    /// <summary>Test seam: what sends the files (normally <see cref="FileSender.SendAsync"/>).</summary>
    internal static Func<IReadOnlyList<FileSender.Item>, IReadOnlyList<string>, string, Action<string>, Task<FileSender.Result>>? SendOverride { get; set; }

    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary><c>folder.list</c>: a page of the folder, read now unless a reading of the last minute is at hand.</summary>
    public static async Task<TrayFolderListed> ListAsync(TrayFolderListRequest request)
    {
        if (FolderShares.Find(request.Folder) is not { } folder) return new(request.Id, null, FolderErrors.UnknownFolder);
        var scan = await ScanAsync(folder, fresh: request.Cursor is null);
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
                Unreadable.GetOrAdd(folder.Id, _ => new(StringComparer.Ordinal))[key] = Now() + HoldUnreadable;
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
        if (Scans.TryGetValue(folder.Id, out var cached) && cached.Root == folder.Path && now - cached.UsedAt <= KeepScan
            && !(fresh && cached.Scan.IsCompleted && now - DateTimeOffset.FromUnixTimeMilliseconds(cached.Scan.Result.Id) > TimeSpan.FromSeconds(5)))
        {
            cached.UsedAt = now;
            return await cached.Scan;
        }
        var exclude = Unreadable.TryGetValue(folder.Id, out var held)
            ? held.Where(kv => kv.Value > now).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
            : null;
        if (held is not null) foreach (var gone in held.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) held.TryRemove(gone, out _);
        var path = folder.Path;
        var next = new Cached(Task.Run(() => FolderScanner.Scan(path, now, exclude)), path);
        Scans[folder.Id] = next;
        return await next.Scan;
    }

    /// <summary>Forgets readings (a folder removed or its path changed; tests).</summary>
    internal static void Reset()
    {
        Scans.Clear();
        Unreadable.Clear();
    }
}
