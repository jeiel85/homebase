using System.IO;
using System.Text.Json;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Tray.Services.Mobile;

/// <summary>
/// One folder this Windows user offers phones (DECISIONS M-82). <see cref="Path"/> never leaves this PC: the Agent and
/// the phones know the folder by <see cref="Id"/> and <see cref="Label"/>. The last-* fields say how it went lately, for the
/// settings page.
/// </summary>
internal sealed record FolderShare(
    string Id,
    string Label,
    string Path,
    IReadOnlyList<string> Phones,
    DateTimeOffset? LastAskedAt = null,
    string? LastAskedBy = null,
    DateTimeOffset? LastSentAt = null,
    int LastSentFiles = 0,
    string? LastError = null);

/// <summary>
/// The folders this Windows user offers phones (DECISIONS M-82), in <c>%LOCALAPPDATA%\Homebase\folders.json</c>.
/// </summary>
internal static class FolderShares
{
    private sealed record Stored(IReadOnlyList<FolderShare>? Folders);

    private static readonly object Gate = new();
    private static List<FolderShare>? _cache;

    /// <summary>Overrides the file (tests).</summary>
    internal static string? PathOverride { get; set; }

    private static string PathName => PathOverride ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Homebase", "folders.json");

    /// <summary>A file kept beside the list, named after it (<c>folders-&lt;suffix&gt;.json</c>).</summary>
    internal static string BesidePath(string suffix) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(PathName)!,
            System.IO.Path.GetFileNameWithoutExtension(PathName) + "-" + suffix + ".json");

    /// <summary>The folders or their phones changed (not the last-* fields). Raised on the thread that changed them.</summary>
    public static event Action? Changed;

    public static IReadOnlyList<FolderShare> List()
    {
        lock (Gate) return Load().ToList();
    }

    public static FolderShare? Find(string id)
    {
        lock (Gate) return Load().FirstOrDefault(f => f.Id == id);
    }

    /// <summary>What the Agent is told (<c>folders.ready</c>): ids, labels and phones, no paths.</summary>
    public static TrayFolders Payload() =>
        new(List().Select(f => new TrayFolder(f.Id, f.Label, f.Phones)).ToList());

    /// <summary>Adds <paramref name="path"/> under a label made from its name; null when it is offered already or the list is full.</summary>
    public static FolderShare? Add(string path, IReadOnlyList<string> phones)
    {
        FolderShare added;
        lock (Gate)
        {
            var list = Load();
            var full = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            if (list.Count >= FolderProtocol.MaxFolders
                || list.Any(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)))
                return null;
            added = new FolderShare(ClipProtocol.NewId(), LabelOf(full), full, phones.Distinct(StringComparer.Ordinal).ToList());
            list.Add(added);
            Save(list);
        }
        Changed?.Invoke();
        return added;
    }

    public static void Remove(string id)
    {
        lock (Gate)
        {
            var list = Load();
            if (list.RemoveAll(f => f.Id == id) == 0) return;
            Save(list);
        }
        Changed?.Invoke();
    }

    /// <summary>Sets the folder's phones; the ones added, to tell them.</summary>
    public static IReadOnlyList<string> SetPhones(string id, IReadOnlyList<string> phones)
    {
        IReadOnlyList<string> added;
        lock (Gate)
        {
            var list = Load();
            var i = list.FindIndex(f => f.Id == id);
            if (i < 0) return Array.Empty<string>();
            var next = phones.Distinct(StringComparer.Ordinal).ToList();
            added = next.Except(list[i].Phones, StringComparer.Ordinal).ToList();
            if (next.Count == list[i].Phones.Count && added.Count == 0) return added;
            list[i] = list[i] with { Phones = next };
            Save(list);
        }
        Changed?.Invoke();
        return added;
    }

    /// <summary>Records a phone looking at the folder, or files sent; quiet (no <see cref="Changed"/>).</summary>
    public static void Note(string id, Func<FolderShare, FolderShare> update)
    {
        lock (Gate)
        {
            var list = Load();
            var i = list.FindIndex(f => f.Id == id);
            if (i < 0) return;
            list[i] = update(list[i]);
            Save(list);
        }
    }

    /// <summary>The folder's name as a label, cut to <see cref="FolderProtocol.MaxLabelChars"/>; a drive root gets its letter.</summary>
    internal static string LabelOf(string full)
    {
        var name = System.IO.Path.GetFileName(full.TrimEnd(System.IO.Path.DirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) name = L.FoldDriveLabel(full.TrimEnd(':', System.IO.Path.DirectorySeparatorChar));
        return name.Length > FolderProtocol.MaxLabelChars ? name[..FolderProtocol.MaxLabelChars] : name;
    }

    private static List<FolderShare> Load()
    {
        if (_cache is not null && PathOverride is null) return _cache;
        try
        {
            var stored = File.Exists(PathName) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(PathName), MobileProtocol.Json) : null;
            _cache = stored?.Folders?
                .Where(f => f is { Label: not null, Path.Length: > 0, Phones: not null } && ClipProtocol.IsValidId(f.Id))
                .ToList() ?? new List<FolderShare>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            TrayLog.Warn("Folders", $"Could not read the folder list: {ex.Message}");
            _cache = new List<FolderShare>();
        }
        return _cache;
    }

    private static void Save(List<FolderShare> list)
    {
        _cache = list;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
            var tmp = PathName + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(list), MobileProtocol.Json));
            File.Move(tmp, PathName, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TrayLog.Warn("Folders", $"Could not save the folder list: {ex.Message}");
        }
    }
}
