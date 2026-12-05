using System.Globalization;
using System.IO;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Tray.Services.Mobile;

/// <summary>
/// One reading of a folder offered to phones (DECISIONS M-82): its files sorted by path then name, so pages stay in step.
/// <see cref="Id"/> is when it was read (Unix ms) and names the pages' cursors; <see cref="Skipped"/> files are larger
/// than one transfer may carry. <see cref="Error"/> is a <see cref="FolderErrors"/> code when the folder could not be read.
/// </summary>
internal sealed class FolderScan
{
    public FolderScan(long id, IReadOnlyList<FolderEntry> entries, int skipped, string? error = null, bool partial = false)
    {
        Id = id;
        Entries = entries;
        Skipped = skipped;
        Error = error;
        Partial = partial;
        var index = new Dictionary<string, FolderEntry>(entries.Count, StringComparer.Ordinal);
        foreach (var e in entries) index[FolderScanner.Key(e.Path, e.Name)] = e;
        Index = index;
    }

    public long Id { get; }
    public IReadOnlyList<FolderEntry> Entries { get; }
    public int Skipped { get; }
    public string? Error { get; }
    /// <summary>A sub-folder could not be read: what is missing from <see cref="Entries"/> may still be there.</summary>
    public bool Partial { get; }
    public IReadOnlyDictionary<string, FolderEntry> Index { get; }
}

/// <summary>
/// Reads a folder for phones, with the signed-in user's rights (DECISIONS M-82). Left out: hidden and system files and
/// folders, names that start with <c>.</c> (hidden by custom on phones, macOS and Linux, and where apps keep their own
/// data: <c>.git</c>, <c>.moa</c>), junctions and symbolic links (they can lead out of the folder — other reparse points,
/// such as OneDrive's files and folders, are read like any other, #145), Windows' and Office's
/// own bits (<c>desktop.ini</c>, <c>Thumbs.db</c>, <c>~$</c> lock files), names a phone could not keep and folders deeper
/// than <see cref="FolderProtocol.MaxDepth"/>. Files that were just written (they may still be growing), files that could not
/// be opened lately and files only in the cloud (OneDrive's "online-only": reading one would download it, #145) are listed
/// with <c>wait</c>: there, but not to fetch now — and not to take for deleted (Codex review on #142). A sub-folder that can't
/// be read makes the listing <c>partial</c>. Nothing here watches the folder.
/// </summary>
internal static class FolderScanner
{
    /// <summary>A file written this recently is left for the next look: it may still be being written.</summary>
    internal static readonly TimeSpan Settling = TimeSpan.FromSeconds(30);

    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        // A sub-folder without rights must throw, not read as empty: its files are unknown, not deleted (partial).
        IgnoreInaccessible = false,
        // Not ReparsePoint: OneDrive's files and folders are reparse points too. Links are told by IsLink instead (#145).
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        ReturnSpecialDirectories = false,
    };

    /// <summary>The key of a file in <see cref="FolderScan.Index"/>.</summary>
    public static string Key(string path, string name) => path.Length == 0 ? name : path + "/" + name;

    /// <summary>Reads <paramref name="root"/>; <paramref name="exclude"/> holds keys (<see cref="Key"/>) to leave out.</summary>
    public static FolderScan Scan(string root, DateTimeOffset now, IReadOnlySet<string>? exclude = null, int maxEntries = FolderProtocol.MaxEntries)
    {
        var id = now.ToUnixTimeMilliseconds();
        DirectoryInfo top;
        try
        {
            top = new DirectoryInfo(root);
            if (!top.Exists || IsLink(top)) return new FolderScan(id, Array.Empty<FolderEntry>(), 0, FolderErrors.Unavailable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return new FolderScan(id, Array.Empty<FolderEntry>(), 0, FolderErrors.Unavailable);
        }

        var entries = new List<FolderEntry>();
        var skipped = 0;
        var partial = false;
        var settledBefore = now - Settling;
        var stack = new Stack<(DirectoryInfo Dir, string Path, int Depth)>();
        stack.Push((top, "", 0));
        try
        {
            while (stack.Count > 0)
            {
                var (dir, path, depth) = stack.Pop();
                IEnumerable<FileSystemInfo> items;
                try { items = dir.EnumerateFileSystemInfos("*", Options).ToList(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    if (depth == 0) return new FolderScan(id, Array.Empty<FolderEntry>(), 0, FolderErrors.Unavailable);
                    partial = true; // a sub-folder that can't be read: its files are unknown, not gone
                    continue;
                }
                foreach (var item in items)
                {
                    if (!FolderProtocol.IsValidName(item.Name) || item.Name.StartsWith('.') || IsLink(item)) continue;
                    if (item is DirectoryInfo sub)
                    {
                        if (depth + 1 <= FolderProtocol.MaxDepth) stack.Push((sub, Key(path, sub.Name), depth + 1));
                        continue;
                    }
                    if (item is not FileInfo file || IsOwnBit(file.Name)) continue;
                    if (file.Length > TransferProtocol.MaxFileBytes)
                    {
                        skipped++;
                        continue;
                    }
                    var wait = (exclude is not null && exclude.Contains(Key(path, file.Name))) || file.LastWriteTimeUtc > settledBefore.UtcDateTime
                               || IsCloudOnly(file);
                    entries.Add(new FolderEntry(path, file.Name, file.Length, new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                        wait ? true : null));
                    if (entries.Count > maxEntries) return new FolderScan(id, Array.Empty<FolderEntry>(), 0, FolderErrors.TooMany);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new FolderScan(id, Array.Empty<FolderEntry>(), 0, FolderErrors.Unavailable);
        }
        entries.Sort((a, b) =>
        {
            var byPath = string.CompareOrdinal(a.Path, b.Path);
            return byPath != 0 ? byPath : string.CompareOrdinal(a.Name, b.Name);
        });
        return new FolderScan(id, entries, skipped, partial: partial);
    }

    /// <summary>The file's data is not on this PC (OneDrive "online-only", or another offline store): opening it fetches it.</summary>
    internal static bool IsCloudOnly(FileSystemInfo item) => (item.Attributes & CloudOnly) != 0;

    // FILE_ATTRIBUTE_OFFLINE, FILE_ATTRIBUTE_RECALL_ON_OPEN (0x40000) and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS (0x400000):
    // what Windows' cloud files show for a placeholder whose content is not downloaded.
    private const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    /// <summary>
    /// A junction or symbolic link — what can lead out of the folder. Other reparse points (OneDrive's placeholders, dedup)
    /// are the files themselves: a process that sees them as such (PowerShell does; the Tray mostly doesn't) must still read
    /// them, or a whole OneDrive folder would read as unavailable (#145).
    /// </summary>
    internal static bool IsLink(FileSystemInfo item)
    {
        if (!item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        try { return item.LinkTarget is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // a reparse point that can't be read is not followed
        }
    }

    private static bool IsOwnBit(string name) =>
        name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("~$", StringComparison.Ordinal);

    /// <summary>
    /// The page of <paramref name="scan"/> that starts at <paramref name="cursor"/> (null: the first). Cursors are
    /// <c>&lt;scan id&gt;-&lt;index&gt;</c>: one from another reading gives <see cref="FolderErrors.ScanChanged"/>.
    /// A page holds at most <see cref="FolderProtocol.MaxPageEntries"/> entries and about <see cref="FolderProtocol.MaxPageBytes"/>.
    /// </summary>
    public static (FolderPage? Page, string? Error) Page(FolderScan scan, string folderId, string? cursor)
    {
        if (scan.Error is { } error) return (null, error);
        var start = 0;
        if (cursor is not null)
        {
            var dash = cursor.IndexOf('-');
            if (dash <= 0
                || !long.TryParse(cursor.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var scanId)
                || !int.TryParse(cursor.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out start))
                return (null, FolderErrors.Invalid);
            if (scanId != scan.Id) return (null, FolderErrors.ScanChanged);
            if (start > scan.Entries.Count) return (null, FolderErrors.Invalid);
        }
        var entries = new List<FolderEntry>();
        long bytes = 0;
        var i = start;
        for (; i < scan.Entries.Count && entries.Count < FolderProtocol.MaxPageEntries; i++)
        {
            var e = scan.Entries[i];
            // Over the bridge a non-ASCII character is a 6-byte escape: count every character as that.
            var cost = 6L * (e.Path.Length + e.Name.Length) + 96;
            if (entries.Count > 0 && bytes + cost > FolderProtocol.MaxPageBytes) break;
            bytes += cost;
            entries.Add(e);
        }
        var next = i < scan.Entries.Count ? string.Create(CultureInfo.InvariantCulture, $"{scan.Id}-{i}") : null;
        return (new FolderPage(MobileProtocol.Schema, folderId, scan.Id, entries, next, start == 0 ? scan.Skipped : 0,
            start == 0 && scan.Partial ? true : null), null);
    }

    /// <summary>
    /// The full path of <paramref name="file"/> under <paramref name="root"/>, when it stays inside it and no folder on the
    /// way is a junction or link; else null.
    /// </summary>
    public static string? Resolve(string root, FolderFileRef file)
    {
        if (!FolderProtocol.IsValidPath(file.Path) || !FolderProtocol.IsValidName(file.Name)) return null;
        try
        {
            var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            var dir = top;
            foreach (var part in file.Path.Length == 0 ? Array.Empty<string>() : file.Path.Split('/'))
            {
                dir = Path.Combine(dir, part);
                var info = new DirectoryInfo(dir);
                if (!info.Exists || IsLink(info)) return null;
            }
            var full = Path.GetFullPath(Path.Combine(dir, file.Name));
            if (!full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
            var target = new FileInfo(full);
            return target.Exists && !IsLink(target) ? full : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return null;
        }
    }
}
