using System.Text.Json;
using LocalOpsBot.Core.Push;

namespace LocalOpsBot.Core.Mobile;

/// <summary>
/// PC folders kept on a phone, one way (DECISIONS M-82, <c>docs/FOLDER_TO_PHONE.md</c>). The PC never pushes files: the
/// phone asks.
/// <list type="bullet">
/// <item><c>GET /api/v1/folder</c> → the folders this PC offers the asking phone (<see cref="FolderListing"/>).</item>
/// <item><c>GET /api/v1/folder/list?id=&amp;cursor=</c> → one page of the folder's files (<see cref="FolderPage"/>), read by
/// the signed-in user's Tray when asked (nothing watches the folder).</item>
/// <item><c>POST /api/v1/folder/pull</c> (<see cref="FolderPullRequest"/>) → the Tray hands those files to the Agent as a
/// send of M-65 for that phone alone, without a push; the answer names the transfer (<see cref="FolderPullResult"/>), which
/// the phone fetches with <c>offer</c>/<c>fetch</c>/<c>received</c>. Until the Tray has written every file, <c>offer</c>
/// answers 409 <see cref="TransferErrors.Preparing"/>.</item>
/// <item>A push of kind <see cref="PushKind"/> (<see cref="FolderNotice"/>) only when the user asks the PC to tell the
/// phones now, or gives a folder to a phone.</item>
/// </list>
/// Every body both ways is a <see cref="ClipEnvelope"/> under the clipboard key agreed with that phone (M-62), so file names
/// never show to anything that sees only the bearer token.
/// </summary>
public static class FolderProtocol
{
    public const string Path = "/api/v1/folder";
    public const string ListPath = "/api/v1/folder/list";
    public const string PullPath = "/api/v1/folder/pull";

    /// <summary><c>kind</c> of the push that tells a phone to look at a folder now.</summary>
    public const string PushKind = "folder";

    /// <summary>What a phone that keeps PC folders lists in <c>features</c> of <c>POST /api/v1/push</c>.</summary>
    public const string Feature = "folder";

    /// <summary>Most entries in one page.</summary>
    public const int MaxPageEntries = 5000;

    /// <summary>
    /// A page's rough size limit (its JSON over the Tray's bridge, where non-ASCII costs 6 bytes a character): well under
    /// <see cref="MobileBridge.MaxFrameBytes"/>.
    /// </summary>
    public const int MaxPageBytes = 640 * 1024;

    /// <summary>Most files in one folder (sub-folders included); a bigger one is not offered.</summary>
    public const int MaxEntries = 100_000;

    /// <summary>Deepest sub-folder path, in folders.</summary>
    public const int MaxDepth = 16;

    /// <summary>A folder's label as shown on the phone.</summary>
    public const int MaxLabelChars = 80;

    /// <summary>Most folders a PC offers.</summary>
    public const int MaxFolders = 20;

    /// <summary>Push TTL: a phone that is off for longer looks on its own schedule anyway.</summary>
    public const int PushTtlSeconds = 6 * 3600;

    /// <summary>Request body cap for <c>POST /api/v1/folder/pull</c>.</summary>
    public const int MaxPullBodyBytes = 256 * 1024;

    /// <summary>
    /// A folder path as sent: empty for the folder itself, else folder names joined with <c>/</c> — none empty,
    /// <c>.</c>, <c>..</c>, holding a back slash, a colon or a control character, at most <see cref="MaxDepth"/>.
    /// </summary>
    public static bool IsValidPath(string? path)
    {
        if (path is null) return false;
        if (path.Length == 0) return true;
        if (path.Length > 4096) return false;
        var parts = path.Split('/');
        return parts.Length <= MaxDepth && parts.All(IsValidName);
    }

    /// <summary>One file or folder name: not empty, not <c>.</c>/<c>..</c>, no separator, colon or control character.</summary>
    public static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= 255 } && name != "." && name != ".."
        && !name.Any(c => c is '/' or '\\' or ':' || char.IsControl(c));
}

/// <summary>Error codes of the folder routes.</summary>
public static class FolderErrors
{
    /// <summary>409: nobody is signed in to this PC, so nothing can read the folder now.</summary>
    public const string NoUserSession = "no_user_session";
    /// <summary>410: this PC no longer offers that folder to this phone.</summary>
    public const string UnknownFolder = "unknown_folder";
    /// <summary>409: the folder changed since the page or list the phone holds; list it again from the start.</summary>
    public const string ScanChanged = "scan_changed";
    /// <summary>409: the folder can't be read now (moved, a drive that is gone, no rights).</summary>
    public const string Unavailable = "folder_unavailable";
    /// <summary>409: more than <see cref="FolderProtocol.MaxEntries"/> files.</summary>
    public const string TooMany = "too_many_files";
    /// <summary>400: a file the folder's last listing doesn't have, or a request out of bounds.</summary>
    public const string Invalid = "invalid_request";
    /// <summary>503: the Tray did not answer in time.</summary>
    public const string Timeout = "tray_timeout";
}

/// <summary>One folder offered to a phone.</summary>
public sealed record FolderSummary(string Id, string Label);

/// <summary>Sealed in <c>GET /api/v1/folder</c>.</summary>
public sealed record FolderListing(int Schema, IReadOnlyList<FolderSummary> Folders);

/// <summary>
/// One file: <see cref="Path"/> is the folder it is in, relative to the offered folder (see
/// <see cref="FolderProtocol.IsValidPath"/>); <see cref="Mtime"/> is its last write time in Unix milliseconds.
/// <see cref="Wait"/>: the file is there but can't be sent now (written moments ago, or in use) — the phone neither
/// fetches it nor takes it for deleted. Left out (null) otherwise.
/// </summary>
public sealed record FolderEntry(string Path, string Name, long Size, long Mtime, bool? Wait = null);

/// <summary>
/// Sealed in <c>GET /api/v1/folder/list</c>: one page of a folder's files as last read at <see cref="ScannedAt"/> (Unix ms).
/// <see cref="Next"/> is the cursor of the next page, null on the last. <see cref="Skipped"/>: files left out because they
/// are larger than one transfer may carry (<see cref="TransferProtocol.MaxFileBytes"/>), on the first page only.
/// <see cref="Partial"/> (first page only): part of the folder could not be read (a sub-folder without rights), so a file
/// missing from the listing may still be on the PC — the phone deletes nothing on such a listing. Left out (null) otherwise.
/// </summary>
public sealed record FolderPage(int Schema, string Id, long ScannedAt, IReadOnlyList<FolderEntry> Entries, string? Next, int Skipped = 0,
    bool? Partial = null);

/// <summary>One file of a pull, as the listing named it.</summary>
public sealed record FolderFileRef(string Path, string Name);

/// <summary>
/// Sealed in the body of <c>POST /api/v1/folder/pull</c> (envelope id = the folder id): up to
/// <see cref="TransferProtocol.MaxFiles"/> files of the listing, together at most <see cref="TransferProtocol.MaxTransferBytes"/>.
/// </summary>
public sealed record FolderPullRequest(int Schema, string Id, IReadOnlyList<FolderFileRef> Files);

/// <summary>Sealed in the answer (envelope id = the transfer id): the files, in the order asked, as an M-65 transfer.</summary>
public sealed record FolderPullResult(int Schema, string Transfer);

/// <summary>Sealed in the <c>folder</c> push (id = the folder id).</summary>
public sealed record FolderNotice(int Schema, string Id, string Label);

public static class FolderMessages
{
    public static ClipEnvelope Seal<T>(byte[] clipKey, string id, T content, byte[]? nonce = null)
    {
        var (n, data) = ClipCrypto.Seal(clipKey, JsonSerializer.SerializeToUtf8Bytes(content, ClipProtocol.ContentJson), nonce);
        return new ClipEnvelope(MobileProtocol.Schema, id, n, data);
    }

    /// <summary>What <paramref name="envelope"/> seals, or null when it doesn't open or isn't of this schema.</summary>
    public static T? Open<T>(byte[] clipKey, ClipEnvelope? envelope) where T : class
    {
        if (envelope is null || envelope.Schema != MobileProtocol.Schema || !ClipProtocol.IsValidId(envelope.Id)) return null;
        var plain = ClipCrypto.Open(clipKey, envelope.Nonce, envelope.Data);
        if (plain is null) return null;
        try { return JsonSerializer.Deserialize<T>(plain, ClipProtocol.ContentJson); }
        catch (JsonException) { return null; }
    }

    /// <summary>The plaintext <c>folder</c> push for one phone (a <see cref="ClipPushEnvelope"/>, id = the folder id).</summary>
    public static byte[] PushPlaintext(string pcId, byte[] clipKey, FolderNotice notice, byte[]? nonce = null)
    {
        var (n, data) = ClipCrypto.Seal(clipKey, JsonSerializer.SerializeToUtf8Bytes(notice, ClipProtocol.ContentJson), nonce);
        return JsonSerializer.SerializeToUtf8Bytes(
            new ClipPushEnvelope(MobileProtocol.Schema, FolderProtocol.PushKind, pcId, notice.Id, n, data), MobileProtocol.Json);
    }

    /// <summary>
    /// A pull within bounds: the folder's id, 1–<see cref="TransferProtocol.MaxFiles"/> files with valid paths and names, no
    /// file twice. Null when fine, else <see cref="FolderErrors.Invalid"/>.
    /// </summary>
    public static string? Check(FolderPullRequest? request, string folderId)
    {
        if (request is not { Schema: MobileProtocol.Schema, Files: { Count: > 0 and <= TransferProtocol.MaxFiles } files }
            || request.Id != folderId)
            return FolderErrors.Invalid;
        if (files.Any(f => f is null || !FolderProtocol.IsValidPath(f.Path) || !FolderProtocol.IsValidName(f.Name))) return FolderErrors.Invalid;
        return files.Select(f => f.Path + "/" + f.Name).Distinct(StringComparer.Ordinal).Count() == files.Count ? null : FolderErrors.Invalid;
    }
}

// ── Tray ↔ Agent (bridge) ─────────────────────────────────────────────────────

/// <summary>One folder this Tray's user offers: to which phones (device ids). The path stays with the Tray.</summary>
public sealed record TrayFolder(string Id, string Label, IReadOnlyList<string> Phones);

/// <summary><c>folders.ready</c>: the folders this Tray offers, on connect and whenever they change.</summary>
public sealed record TrayFolders(IReadOnlyList<TrayFolder> Folders);

/// <summary><c>folder.list</c> (Agent → Tray, with an id): a page of <see cref="Folder"/> from <see cref="Cursor"/> (null = first).</summary>
public sealed record TrayFolderListRequest(string Id, string Folder, string? Cursor);

/// <summary><c>folder.listed</c> (Tray → Agent): the page, or a <see cref="FolderErrors"/> code.</summary>
public sealed record TrayFolderListed(string Id, FolderPage? Page, string? Error = null);

/// <summary><c>folder.pull</c> (Agent → Tray, with an id): send these files of <see cref="Folder"/> to phone <see cref="Device"/>.</summary>
public sealed record TrayFolderPullRequest(string Id, string Folder, string Device, IReadOnlyList<FolderFileRef> Files);

/// <summary>
/// <c>folder.pulled</c> (Tray → Agent): the send's id as soon as the Agent gave one (the files are still being written),
/// or why not (<see cref="FolderErrors"/>, <see cref="TransferErrors"/>).
/// </summary>
public sealed record TrayFolderPulled(string Id, string? Transfer, string? Error = null);

/// <summary><c>folder.notify</c> (Tray → Agent, request): push <see cref="Folder"/> to its phones now, or to <see cref="Phones"/> only.</summary>
public sealed record FolderNotifyRequest(string Folder, IReadOnlyList<string>? Phones = null);

/// <summary><c>folder.notify</c> answer: how many phones were told.</summary>
public sealed record FolderNotifyResult(int Notified, string? Error = null);
