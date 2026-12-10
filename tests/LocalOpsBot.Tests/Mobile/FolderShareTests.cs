using LocalOpsBot.Core.Delivery;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Core.Push;
using LocalOpsBot.Infrastructure.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>
/// PC folders kept on phones (DECISIONS M-82), the Agent's half: the routes check the phone and seal for it, the Tray
/// (faked here) reads and sends, and a pull is an M-65 send for that phone alone — no push, and "preparing" until written.
/// </summary>
public class FolderShareTests : IDisposable
{
    private const string FolderId = "3a4b5c6d7e8f90a1b2c3d4e5f6a7b8c9";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-folder-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new();
    private readonly InMemoryDeviceStore _store = new("6f1c0d2e9b8a4c7d");
    private readonly InMemoryClipKeys _keys = new();
    private readonly PairingService _pairing;
    private readonly List<(PushTarget Target, byte[] Plaintext)> _pushed = new();
    private readonly FileSendService _sends;
    private readonly FolderShareService _folders;
    private readonly List<TrayFolder> _offered = new();
    private readonly List<TrayFolderPullRequest> _pulls = new();
    private Func<TrayFolderListRequest, TrayFolderListed?> _tray = r => new(r.Id, FolderGoldenTests.FixturePage());
    private bool _signedIn = true;

    public FolderShareTests()
    {
        _pairing = new PairingService(_store, _time);
        Task<PushSendResult> Push(PushTarget t, byte[] p, CancellationToken _)
        {
            lock (_pushed) _pushed.Add((t, p));
            return Task.FromResult(PushSendResult.Sent);
        }
        _sends = new FileSendService(_dir, _store, _keys, _time, NullLogger.Instance, Push, freeSpace: _ => 100L * 1024 * 1024 * 1024);
        _folders = new FolderShareService(_store, _keys, NullLogger.Instance, Push)
        {
            Folders = () => _offered.ToList(),
            TrayPresent = () => _signedIn,
            List = (r, _, _) => Task.FromResult(_tray(r)),
            // The Tray: checks nothing here (its own tests do), begins a send for the phone, answers with the id.
            Pull = (r, _, _) =>
            {
                _pulls.Add(r);
                var begun = _sends.Begin(new FilesBeginRequest([ClipTargetKeys.Device(r.Device)],
                    r.Files.Select(f => new TransferFile(f.Name, 3)).ToList(), r.Folder));
                return Task.FromResult<TrayFolderPulled?>(new(r.Id, begun.Id, begun.Error));
            },
        };
    }

    private (string Token, byte[] Key, MobileDeviceInfo Device) Phone(string name = "Galaxy S24", bool folder = true)
    {
        var (code, _) = _pairing.Begin();
        var token = _pairing.TryPair(code, name, "SM-S921N", null).Token!;
        var device = _store.Authenticate(token)!;
        _store.SetPushSubscription(device.DeviceId, new PushSubscription("https://ntfy.sh/up" + device.DeviceId, "k", "a", _time.GetUtcNow(),
            Features: folder ? [ClipProtocol.Feature, FileSendProtocol.Feature, FolderProtocol.Feature] : [ClipProtocol.Feature, FileSendProtocol.Feature]));
        var key = RandomNumberGenerator.GetBytes(32);
        _keys.Set(ClipTargetKeys.Device(device.DeviceId), key);
        return (token, key, device);
    }

    private MobileApiServer Api()
    {
        var options = Options.Create(new MobileOptions { Enabled = true });
        var hub = new LiveSnapshotHub(new FakeSampler(), options, TimeProvider.System, NullLogger<LiveSnapshotHub>.Instance);
        return new MobileApiServer(hub, _pairing, _store, new TailscaleAddressResolver(NullLogger<TailscaleAddressResolver>.Instance),
            new LanAddressResolver(NullLogger<LanAddressResolver>.Instance), options, NullLogger<MobileApiServer>.Instance, sends: _sends,
            folders: _folders);
    }

    private static HttpRequestHead Req(string method, string path, string token, string? query = null) =>
        new(method, path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + token }, query);

    private static string? ErrorOf(string json) => JsonDocument.Parse(json).RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;

    private static T Open<T>(byte[] key, string json) where T : class =>
        FolderMessages.Open<T>(key, JsonSerializer.Deserialize<ClipEnvelope>(json, MobileProtocol.Json))!;

    private static byte[] PullBody(byte[] key, params FolderFileRef[] files) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
        FolderMessages.Seal(key, FolderId, new FolderPullRequest(MobileProtocol.Schema, FolderId, files)), MobileProtocol.Json));

    [Fact]
    public async Task A_phone_sees_only_its_folders_and_nothing_while_nobody_is_signed_in()
    {
        var (token, key, phone) = Phone();
        var (otherToken, otherKey, _) = Phone("Pixel");
        var api = Api();

        // Nobody signed in: not "no folders" — the phone must keep what it has.
        _signedIn = false;
        var (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.Path, token), null, default);
        Assert.Equal((409, FolderErrors.NoUserSession), (status, ErrorOf(json)));
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}"), null, default);
        Assert.Equal((409, FolderErrors.NoUserSession), (status, ErrorOf(json)));

        // Signed in, nothing offered yet: an empty list, and a folder id it doesn't offer is gone.
        _signedIn = true;
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.Path, token), null, default);
        Assert.Equal(200, status);
        Assert.Empty(Open<FolderListing>(key, json).Folders);
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}"), null, default);
        Assert.Equal((410, FolderErrors.UnknownFolder), (status, ErrorOf(json)));

        _offered.Add(new TrayFolder(FolderId, "업무 자료", [phone.DeviceId]));
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.Path, token), null, default);
        Assert.Equal(new FolderSummary(FolderId, "업무 자료"), Assert.Single(Open<FolderListing>(key, json).Folders));
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.Path, otherToken), null, default);
        Assert.Empty(Open<FolderListing>(otherKey, json).Folders);

        // Another phone can't read or pull a folder that isn't offered to it.
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, otherToken, $"id={FolderId}"), null, default);
        Assert.Equal((410, FolderErrors.UnknownFolder), (status, ErrorOf(json)));
        (status, json) = await api.HandleRestAsync(Req("POST", FolderProtocol.PullPath, otherToken),
            PullBody(otherKey, new FolderFileRef("", "읽어 보기.txt")), default);
        Assert.Equal((410, FolderErrors.UnknownFolder), (status, ErrorOf(json)));
        Assert.Empty(_pulls);
    }

    [Fact]
    public async Task A_page_is_sealed_for_the_phone_and_tray_errors_come_through()
    {
        var (token, key, phone) = Phone();
        _offered.Add(new TrayFolder(FolderId, "업무 자료", [phone.DeviceId]));
        var api = Api();

        var (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}"), null, default);
        Assert.Equal(200, status);
        Assert.Equal(FolderGoldenTests.FixturePage().Entries, Open<FolderPage>(key, json).Entries);

        _tray = r => new(r.Id, null, FolderErrors.ScanChanged);
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}&cursor=1-5"), null, default);
        Assert.Equal((409, FolderErrors.ScanChanged), (status, ErrorOf(json)));
        _tray = _ => null; // the Tray did not answer
        (status, json) = await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}"), null, default);
        Assert.Equal((503, FolderErrors.Timeout), (status, ErrorOf(json)));
        // A page of another folder is not passed on.
        _tray = r => new(r.Id, FolderGoldenTests.FixturePage() with { Id = "00000000000000000000000000000000" });
        Assert.Equal(503, (await api.HandleRestAsync(Req("GET", FolderProtocol.ListPath, token, $"id={FolderId}"), null, default)).Status);
    }

    [Fact]
    public async Task A_pull_is_a_quiet_send_for_that_phone_that_is_preparing_until_written()
    {
        var (token, key, phone) = Phone();
        var (otherToken, _, other) = Phone("Pixel");
        _offered.Add(new TrayFolder(FolderId, "업무 자료", [phone.DeviceId, other.DeviceId]));
        var api = Api();

        var (status, json) = await api.HandleRestAsync(Req("POST", FolderProtocol.PullPath, token),
            PullBody(key, new FolderFileRef("", "a.txt"), new FolderFileRef("2026", "b.txt")), default);
        Assert.Equal(200, status);
        var transfer = Open<FolderPullResult>(key, json).Transfer;
        Assert.Equal(phone.DeviceId, Assert.Single(_pulls).Device);

        // Still being written by the Tray: the phone is told to wait; another phone knows nothing of it.
        (status, json) = await api.HandleRestAsync(Req("GET", FileSendProtocol.OfferPath, token, $"id={transfer}"), null, default);
        Assert.Equal((409, TransferErrors.Preparing), (status, ErrorOf(json)));
        (status, json) = await api.HandleRestAsync(Req("GET", FileSendProtocol.OfferPath, otherToken, $"id={transfer}"), null, default);
        Assert.Equal((409, TransferErrors.Unknown), (status, ErrorOf(json)));

        for (var i = 0; i < 2; i++)
        {
            using (var stream = _sends.OpenForWrite(new TransferPipeRequest(transfer, i, TransferPipeRequest.Write, 3))!) stream.Write("abc"u8);
            _sends.Written(transfer, i, Convert.ToHexString(SHA256.HashData("abc"u8.ToArray())).ToLowerInvariant());
        }
        Assert.True(_sends.Go(transfer));
        for (var i = 0; i < 100; i++)
        {
            (status, json) = await api.HandleRestAsync(Req("GET", FileSendProtocol.OfferPath, token, $"id={transfer}"), null, default);
            if (status == 200) break;
            await Task.Delay(20);
        }
        Assert.Equal(200, status);
        Assert.Equal(["a.txt", "b.txt"], FileSendMessages.OpenOffer(key, JsonSerializer.Deserialize<ClipEnvelope>(json, MobileProtocol.Json))!
            .Files.Select(f => f.Name));
        Assert.Empty(_pushed); // the phone asked: no share push
    }

    [Fact]
    public async Task A_pull_out_of_bounds_or_under_another_key_never_reaches_the_tray()
    {
        var (token, key, phone) = Phone();
        _offered.Add(new TrayFolder(FolderId, "업무 자료", [phone.DeviceId]));
        var api = Api();

        var (status, json) = await api.HandleRestAsync(Req("POST", FolderProtocol.PullPath, token),
            PullBody(RandomNumberGenerator.GetBytes(32), new FolderFileRef("", "a.txt")), default);
        Assert.Equal((400, FolderErrors.Invalid), (status, ErrorOf(json)));
        (status, json) = await api.HandleRestAsync(Req("POST", FolderProtocol.PullPath, token), PullBody(key, new FolderFileRef("..", "a.txt")), default);
        Assert.Equal((400, FolderErrors.Invalid), (status, ErrorOf(json)));
        Assert.Empty(_pulls);
    }

    [Fact]
    public void A_folder_send_needs_no_push_only_a_paired_phone_with_a_key()
    {
        // The phone asks for a folder's files: it needn't take pushes (no UnifiedPush distributor on it).
        var (code, _) = _pairing.Begin();
        var device = _store.Authenticate(_pairing.TryPair(code, "No push", "SM-A556", null).Token!)!;
        var key = ClipTargetKeys.Device(device.DeviceId);
        Assert.Equal(TransferErrors.Invalid, _sends.Begin(new FilesBeginRequest([key], [new TransferFile("a", 1)], FolderId)).Error);
        _keys.Set(key, RandomNumberGenerator.GetBytes(32));
        Assert.NotNull(_sends.Begin(new FilesBeginRequest([key], [new TransferFile("a", 1)], FolderId)).Id);
        // An ordinary send still needs a phone that takes the share push.
        Assert.Equal(TransferErrors.Invalid, _sends.Begin(new FilesBeginRequest([key], [new TransferFile("a", 1)])).Error);
    }

    [Fact]
    public void A_folder_send_must_go_to_exactly_one_phone()
    {
        var (_, _, a) = Phone();
        var (_, _, b) = Phone("Pixel");
        Assert.Equal(TransferErrors.Invalid, _sends.Begin(new FilesBeginRequest(
            [ClipTargetKeys.Device(a.DeviceId), ClipTargetKeys.Device(b.DeviceId)], [new TransferFile("a", 1)], FolderId)).Error);
        Assert.NotNull(_sends.Begin(new FilesBeginRequest([ClipTargetKeys.Device(a.DeviceId)], [new TransferFile("a", 1)], FolderId)).Id);
    }

    [Fact]
    public async Task Tell_phones_now_pushes_the_folder_to_its_phones_that_keep_folders()
    {
        var (_, key, phone) = Phone();
        var (_, _, old) = Phone("Old app", folder: false);
        var (_, _, notOffered) = Phone("Pixel");
        _offered.Add(new TrayFolder(FolderId, "업무 자료", [phone.DeviceId, old.DeviceId]));

        var result = await _folders.NotifyAsync(new FolderNotifyRequest(FolderId), default);
        Assert.Equal(1, result.Notified);
        var (target, plain) = Assert.Single(_pushed);
        Assert.Equal(phone.DeviceId, target.DeviceId);
        var push = JsonSerializer.Deserialize<ClipPushEnvelope>(plain, MobileProtocol.Json)!;
        Assert.Equal((FolderProtocol.PushKind, FolderId), (push.Kind, push.Id));
        var notice = FolderMessages.Open<FolderNotice>(key, new ClipEnvelope(push.Schema, push.Id, push.Nonce, push.Data))!;
        Assert.Equal("업무 자료", notice.Label);

        Assert.Equal(0, (await _folders.NotifyAsync(new FolderNotifyRequest(FolderId, [notOffered.DeviceId]), default)).Notified);
        Assert.Equal(FolderErrors.UnknownFolder, (await _folders.NotifyAsync(new FolderNotifyRequest("nope"), default)).Error);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
