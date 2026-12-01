using System.Text.Json;
using LocalOpsBot.Core.Mobile;
using Microsoft.Extensions.Logging;

namespace LocalOpsBot.Agent.Services.Mobile;

/// <summary>
/// PC folders kept on phones (DECISIONS M-82, <c>docs/FOLDER_TO_PHONE.md</c>). This service never reads a folder: the
/// signed-in user's Tray does, with that user's rights, when a phone asks (<see cref="MobileBridgeServer"/> carries
/// <c>folder.list</c> and <c>folder.pull</c> to it). Here a phone is checked — the folder is offered to it, its body opens
/// with its key — and the answers are sealed for it. A pull becomes an M-65 send (<see cref="FileSendService"/>) for that
/// phone alone, without a push.
/// </summary>
public sealed class FolderShareService
{
    /// <summary>How long a page may take the Tray: a first read of a large folder walks it.</summary>
    internal static readonly TimeSpan ListWait = TimeSpan.FromSeconds(60);
    /// <summary>How long a pull may take the Tray to have an id from the Agent (it writes the files afterwards).</summary>
    internal static readonly TimeSpan PullWait = TimeSpan.FromSeconds(30);

    public delegate Task<TrayFolderListed?> TrayList(TrayFolderListRequest request, TimeSpan wait, CancellationToken ct);
    public delegate Task<TrayFolderPulled?> TrayPull(TrayFolderPullRequest request, TimeSpan wait, CancellationToken ct);

    private readonly IMobileDeviceStore _devices;
    private readonly IClipKeyStore _keys;
    private readonly ClipShareService.PushSender? _push;
    private readonly ILogger _logger;

    public FolderShareService(IMobileDeviceStore devices, IClipKeyStore keys, ILogger logger, ClipShareService.PushSender? push = null)
    {
        _devices = devices;
        _keys = keys;
        _logger = logger;
        _push = push;
    }

    /// <summary>The folders the connected Trays offer (set by the bridge).</summary>
    public Func<IReadOnlyList<TrayFolder>>? Folders { get; set; }

    /// <summary>
    /// Whether a Tray that offers folders is connected (said <c>folders.ready</c>, even with none): without one nobody is
    /// signed in, and a phone must not take "no folders" for "the folder was withdrawn".
    /// </summary>
    public Func<bool>? TrayPresent { get; set; }

    private bool HasTray => TrayPresent?.Invoke() == true;

    /// <summary>Asks the Tray that offers the folder for a page (set by the bridge); null answer = no such Tray now.</summary>
    public TrayList? List { get; set; }

    /// <summary>Asks the Tray that offers the folder to send files (set by the bridge).</summary>
    public TrayPull? Pull { get; set; }

    private IReadOnlyList<TrayFolder> Offered() => Folders?.Invoke() ?? Array.Empty<TrayFolder>();

    private TrayFolder? FolderFor(MobileDeviceInfo device, string? id) =>
        id is null ? null : Offered().FirstOrDefault(f => f.Id == id && f.Phones.Contains(device.DeviceId, StringComparer.Ordinal));

    /// <summary><c>GET /api/v1/folder</c>: the folders offered to the asking phone; 409 while nobody is signed in.</summary>
    public TransferReply Listing(MobileDeviceInfo device)
    {
        if (_keys.Get(ClipTargetKeys.Device(device.DeviceId)) is not { } key) return KeyNeeded();
        if (!HasTray) return NoUser();
        var folders = Offered().Where(f => f.Phones.Contains(device.DeviceId, StringComparer.Ordinal))
            .Select(f => new FolderSummary(f.Id, f.Label)).ToList();
        return Ok(FolderMessages.Seal(key, ClipProtocol.NewId(), new FolderListing(MobileProtocol.Schema, folders)));
    }

    /// <summary><c>GET /api/v1/folder/list?id=&amp;cursor=</c>: one page, read by the Tray.</summary>
    public async Task<TransferReply> PageAsync(MobileDeviceInfo device, string? id, string? cursor, CancellationToken ct)
    {
        if (_keys.Get(ClipTargetKeys.Device(device.DeviceId)) is not { } key) return KeyNeeded();
        if (!ClipProtocol.IsValidId(id) || cursor is { Length: > 200 }) return Error(400, FolderErrors.Invalid, "No such folder or cursor.");
        if (!HasTray || List is not { } list) return NoUser();
        if (FolderFor(device, id) is null) return Error(410, FolderErrors.UnknownFolder, "This PC no longer offers that folder to this phone.");

        var answer = await list(new TrayFolderListRequest(ClipProtocol.NewId(), id!, cursor), ListWait, ct);
        if (answer is null) return Error(503, FolderErrors.Timeout, "The PC's tray did not answer in time.");
        if (answer.Error is { } error) return TrayError(error);
        if (answer.Page is not { } page || page.Id != id) return Error(503, FolderErrors.Timeout, "The PC's tray gave no page.");
        return Ok(FolderMessages.Seal(key, id!, page));
    }

    /// <summary><c>POST /api/v1/folder/pull</c>: the Tray sends these files as an M-65 transfer for this phone only.</summary>
    public async Task<TransferReply> PullAsync(MobileDeviceInfo device, ClipEnvelope? body, CancellationToken ct)
    {
        if (_keys.Get(ClipTargetKeys.Device(device.DeviceId)) is not { } key) return KeyNeeded();
        if (body is null || !ClipProtocol.IsValidId(body.Id)) return Error(400, FolderErrors.Invalid, "Not a folder pull.");
        var request = FolderMessages.Open<FolderPullRequest>(key, body);
        if (request is null) return Error(400, FolderErrors.Invalid, "The pull does not open with this phone's key.");
        if (FolderMessages.Check(request, body.Id) is { } problem) return Error(400, problem, "The pull is out of bounds.");
        if (!HasTray || Pull is not { } pull) return NoUser();
        if (FolderFor(device, request.Id) is null) return Error(410, FolderErrors.UnknownFolder, "This PC no longer offers that folder to this phone.");

        var answer = await pull(new TrayFolderPullRequest(ClipProtocol.NewId(), request.Id, device.DeviceId, request.Files), PullWait, ct);
        if (answer is null) return Error(503, FolderErrors.Timeout, "The PC's tray did not answer in time.");
        if (answer.Error is { } error) return TrayError(error);
        if (!ClipProtocol.IsValidId(answer.Transfer)) return Error(503, FolderErrors.Timeout, "The PC's tray gave no transfer.");
        _logger.LogInformation("Folder {Folder}: {Count} file(s) for {Name} as send {Transfer}.", request.Id, request.Files.Count,
            device.Name, answer.Transfer);
        return Ok(FolderMessages.Seal(key, answer.Transfer!, new FolderPullResult(MobileProtocol.Schema, answer.Transfer!)));
    }

    /// <summary>
    /// <c>folder.notify</c>: a <c>folder</c> push to the folder's phones (or <see cref="FolderNotifyRequest.Phones"/> of them)
    /// that keep PC folders and agreed a key; how many were told.
    /// </summary>
    public async Task<FolderNotifyResult> NotifyAsync(FolderNotifyRequest? request, CancellationToken ct)
    {
        if (request is null || Offered().FirstOrDefault(f => f.Id == request.Folder) is not { } folder) return new(0, FolderErrors.UnknownFolder);
        if (_push is null) return new(0, "push_off");
        var phones = folder.Phones.Where(p => request.Phones is null || request.Phones.Contains(p, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var told = 0;
        foreach (var target in _devices.PushTargets().Where(t => phones.Contains(t.DeviceId) && t.Subscription.Supports(FolderProtocol.Feature)))
        {
            if (_keys.Get(ClipTargetKeys.Device(target.DeviceId)) is not { } key) continue;
            var plain = FolderMessages.PushPlaintext(_devices.PcId, key, new FolderNotice(MobileProtocol.Schema, folder.Id, folder.Label));
            var (ok, error) = await _push(target, plain, ct);
            if (ok) told++;
            else _logger.LogWarning("Folder push to {Name} failed: {Error}", target.DeviceName, error);
        }
        return new(told);
    }

    private static TransferReply TrayError(string error) => error switch
    {
        FolderErrors.NoUserSession => NoUser(),
        FolderErrors.UnknownFolder => Error(410, error, "This PC no longer offers that folder to this phone."),
        FolderErrors.ScanChanged => Error(409, error, "The folder changed; list it again from the start."),
        FolderErrors.Unavailable => Error(409, error, "The folder can't be read on the PC now."),
        FolderErrors.TooMany => Error(409, error, $"The folder has more than {FolderProtocol.MaxEntries} files."),
        FolderErrors.Invalid => Error(400, error, "Those files are not in the folder's listing."),
        TransferErrors.NoSpace => Error(507, error, "Not enough room on the PC to prepare the files."),
        TransferErrors.TooLarge => Error(413, error, "Too large for one transfer."),
        _ => Error(503, FolderErrors.Timeout, "The PC's tray could not do it: " + error),
    };

    private static TransferReply NoUser() => Error(409, FolderErrors.NoUserSession, "Nobody is signed in to this PC.");

    private static TransferReply KeyNeeded() => Error(409, ClipErrors.KeyNeeded, "Agree a clipboard key first.");

    private static TransferReply Ok(ClipEnvelope envelope) => new(200, JsonSerializer.Serialize(envelope, MobileProtocol.Json));

    private static TransferReply Error(int status, string code, string message) =>
        new(status, JsonSerializer.Serialize(new ErrorResponse(MobileProtocol.Schema, code, message), MobileProtocol.Json));
}
