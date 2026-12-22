using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Infrastructure.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>The device group (DECISIONS M-47).</summary>
public class GroupTombstoneTests
{
    [Fact]
    public void Removals_merge_newest_first_and_travel_for_a_week_but_hold_until_let_back_in()
    {
        var time = new ManualTimeProvider();
        var t = new GroupTombstones(time);
        t.Add("pc:a");
        var fresh = t.Merge(new[] { new GroupRemoval("pc:a", time.Now.AddMinutes(-1)), new GroupRemoval("pc:b", time.Now), new GroupRemoval("bogus", time.Now) });

        Assert.Equal(new[] { "pc:b" }, fresh);
        Assert.True(t.IsRemoved("pc:a") && t.IsRemoved("pc:b"));
        Assert.Empty(t.Merge(new[] { new GroupRemoval("pc:c", time.Now - GroupTombstones.Keep - TimeSpan.FromHours(1)) }));

        time.Advance(GroupTombstones.Keep + TimeSpan.FromMinutes(1));
        Assert.Empty(t.List()); // no longer told to the others…
        Assert.True(t.IsRemoved("pc:a")); // …but still refused here (M-104): a phone would bring it back otherwise
        Assert.True(new GroupTombstones(time, t.ListAll()).IsRemoved("pc:a")); // after a restart, too

        t.Readmit("pc:a");
        Assert.False(t.IsRemoved("pc:a"));
        Assert.Equal(new[] { "pc:b" }, t.ListAll().Select(r => r.Key));
    }

    [Fact]
    public void The_later_of_a_removal_and_a_hand_pairing_holds_on_every_member()
    {
        var time = new ManualTimeProvider();
        var a = new GroupTombstones(time);
        var b = new GroupTombstones(time);
        a.Add("pc:x");
        Assert.Equal(new[] { "pc:x" }, b.Merge(a.List(), a.ListReadmitted()));

        // Let back in on A: B's older removal doesn't take it out again, and B hears that it may stop refusing it.
        time.Advance(TimeSpan.FromMinutes(5));
        a.Readmit("pc:x");
        Assert.Empty(a.Merge(b.List(), b.ListReadmitted()));
        Assert.False(a.IsRemoved("pc:x"));
        Assert.Empty(b.Merge(a.List(), a.ListReadmitted()));
        Assert.False(b.IsRemoved("pc:x"));

        // Taken out once more: that is the later decision now, and new to B again.
        time.Advance(TimeSpan.FromMinutes(5));
        a.Add("pc:x");
        Assert.Equal(new[] { "pc:x" }, b.Merge(a.List(), a.ListReadmitted()));
        Assert.True(b.IsRemoved("pc:x"));

        // A removal from a member whose clock runs ahead is overruled by a hand pairing all the same.
        var c = new GroupTombstones(time);
        c.Merge(new[] { new GroupRemoval("pc:y", time.Now.AddHours(3)) });
        c.Readmit("pc:y");
        Assert.Empty(c.Merge(new[] { new GroupRemoval("pc:y", time.Now.AddHours(3)) }));
        Assert.False(c.IsRemoved("pc:y"));
    }

    [Fact]
    public void The_files_keep_old_removals_and_what_was_let_back_in()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hb-tomb-" + Guid.NewGuid().ToString("N"));
        try
        {
            var time = new ManualTimeProvider();
            var t = GroupTombstoneFile.Open(dir, time, NullLogger.Instance);
            t.Add("pc:out");
            t.Add("pc:back");
            t.Readmit("pc:back");

            time.Advance(TimeSpan.FromDays(30));
            var again = GroupTombstoneFile.Open(dir, time, NullLogger.Instance);
            Assert.True(again.IsRemoved("pc:out"));
            Assert.False(again.IsRemoved("pc:back"));
            Assert.Equal(new[] { "pc:back" }, again.ListReadmitted().Select(r => r.Key));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_removal_dated_far_ahead_is_refused_so_it_cannot_keep_a_device_out_for_good()
    {
        // #78: a removal dated a year ahead never expired, and came back after every hand pairing.
        var time = new ManualTimeProvider();
        var t = new GroupTombstones(time);
        Assert.Empty(t.Merge(new[] { new GroupRemoval("pc:a", time.Now.AddDays(365)) }));
        Assert.False(t.IsRemoved("pc:a"));

        // A clock a few hours ahead is still heard.
        Assert.Equal(new[] { "pc:b" }, t.Merge(new[] { new GroupRemoval("pc:b", time.Now.AddHours(3)) }));
        Assert.Empty(new GroupTombstones(time, new[] { new GroupRemoval("pc:c", time.Now + GroupTombstones.FutureSkew + TimeSpan.FromMinutes(1)) }).List());
    }

    [Fact]
    public void An_introduction_code_pairs_once_and_leaves_the_qr_code_alone()
    {
        var store = new InMemoryDeviceStore();
        var pairing = new PairingService(store, TimeProvider.System);
        var (qr, _) = pairing.Begin();
        var (intro, _) = pairing.BeginIntroduction();

        Assert.Equal(PairOutcome.Paired, pairing.TryPair(intro, "WORK", "Windows", DeviceKind.Pc).Outcome);
        Assert.Equal(PairOutcome.InvalidCode, pairing.TryPair(intro, "WORK", "Windows", DeviceKind.Pc).Outcome);
        Assert.Equal(PairOutcome.Paired, pairing.TryPair(qr, "Galaxy", "SM-S921N").Outcome);
    }
}

public class DeviceGroupEndToEndTests : IAsyncLifetime
{
    private readonly List<Node> _nodes = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(90));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var n in _nodes) await n.DisposeAsync();
        _cts.Dispose();
    }

    [Fact]
    public async Task Linking_one_pc_joins_the_whole_group_and_a_removal_reaches_every_member()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        var c = await Node.StartAsync("pc-c", _cts.Token);
        _nodes.AddRange(new[] { a, b, c });

        // B links to A by hand: A links back, so both hold each other's token.
        Assert.True((await b.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-b"), _cts.Token);

        // C links to A by hand. B, in A's group, links to C on the next sync — nobody typed a code.
        Assert.True((await c.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-c"), _cts.Token);
        await b.Group.SyncAsync(_cts.Token);
        Assert.NotNull(b.Links.Hub("pc-c"));
        await Until(() => c.Links.Hub("pc-b"), _cts.Token);

        var groupOfA = a.Group.Describe();
        Assert.Equal(new[] { "pc-b", "pc-c" }, groupOfA.Pcs.Select(p => p.PcId).OrderBy(x => x));
        Assert.All(groupOfA.Pcs, p => Assert.True(p.Token));

        // Taking C out on B takes it out on A too; the removal travels with A's group answer.
        await b.Group.RemoveAsync(GroupKeys.Pc("pc-c"), fanOut: true, _cts.Token);
        Assert.Null(b.Links.Hub("pc-c"));
        Assert.Null(a.Links.Hub("pc-c"));
        Assert.DoesNotContain(a.Store.List(), d => d.Kind == DeviceKind.Pc && a.Board.PcIdOf(d.DeviceId) == "pc-c");
        Assert.Contains(a.Group.Describe().Removed!, r => r.Key == "pc:pc-c");
        Assert.Empty(c.Links.Hubs()); // C was told too and dropped its own links

        // A member never re-introduces a removed PC.
        Assert.Null(await a.Group.IntroduceAsync("pc-c", _cts.Token));
        Assert.Equal("removed", (await a.Group.JoinAsync(c.Api.CreateOffer(introduction: true)!, _cts.Token)).Error);
    }

    // The field case behind M-104: a PC taken out of the group, then installed again with its data kept, was back
    // within minutes and nobody had typed a code. The phone still paired with both PCs saw two PCs that didn't know
    // each other and carried an offer from one to the other, as it does for a new group.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_phone_does_not_bring_a_removed_pc_back_but_a_code_typed_by_hand_does(bool removedPcJoins)
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var x = await Node.StartAsync("pc-x", _cts.Token);
        _nodes.AddRange(new[] { a, x });
        Assert.True((await x.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-x"), _cts.Token);
        await a.Group.RemoveAsync(GroupKeys.Pc("pc-x"), fanOut: true, _cts.Token);
        Assert.Empty(x.Links.Hubs());

        // What the phone does (GroupSync.plan → links): POST /group/offer on one, /group/join on the other.
        var (joiner, target) = removedPcJoins ? (x, a) : (a, x);
        var pairing = new PairingService(target.Store, TimeProvider.System);
        var phoneAtTarget = pairing.TryPair(pairing.Begin().Code, "Galaxy S24", "SM-S921N").Token;
        var (_, offerJson) = await target.Api.HandleRestAsync(Post(GroupPaths.Offer, phoneAtTarget), null, _cts.Token);
        var joined = await joiner.Group.JoinAsync(JsonSerializer.Deserialize<PairingOffer>(offerJson, MobileProtocol.Json)!, _cts.Token);

        Assert.False(joined.Linked);
        Assert.Null(a.Links.Hub("pc-x"));
        Assert.Null(x.Links.Hub("pc-a"));
        Assert.DoesNotContain(a.Store.List(), d => d.Kind == DeviceKind.Pc);
        Assert.Contains(a.Group.Describe().Removed!, r => r.Key == "pc:pc-x");

        // A code typed by hand is the approval, on whichever of the two it is typed; both hold a token again.
        Assert.True((await joiner.Links.LinkAsync(PairingLink.Build(target.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => target.Links.Hub(joiner.Store.PcId), _cts.Token);
        Assert.DoesNotContain(a.Group.Describe().Removed!, r => r.Key == "pc:pc-x");
    }

    // With three PCs, the third still holds the removal when the PC is let back in on another: it must neither take
    // it out again nor keep refusing it (M-104).
    [Fact]
    public async Task A_pc_let_back_in_by_hand_returns_to_the_whole_group()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        var x = await Node.StartAsync("pc-x", _cts.Token);
        _nodes.AddRange(new[] { a, b, x });
        Assert.True((await b.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-b"), _cts.Token);
        Assert.True((await x.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-x"), _cts.Token);
        await b.Group.SyncAsync(_cts.Token);
        await Until(() => x.Links.Hub("pc-b"), _cts.Token);
        await a.Group.RemoveAsync(GroupKeys.Pc("pc-x"), fanOut: true, _cts.Token);
        Assert.Null(b.Links.Hub("pc-x"));
        Assert.Empty(x.Links.Hubs());

        Assert.True((await x.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-x"), _cts.Token);
        await a.Group.SyncAsync(_cts.Token); // reads B's older removal
        Assert.NotNull(a.Links.Hub("pc-x"));
        Assert.NotNull(x.Links.Hub("pc-a"));

        await b.Group.SyncAsync(_cts.Token); // hears it from A, and links to X again
        Assert.NotNull(b.Links.Hub("pc-x"));
        await Until(() => x.Links.Hub("pc-b"), _cts.Token);
    }

    // An uninstalled PC no longer reports, and an Agent started since has never heard from it. Its pairing still
    // names it: taking it out has to reach the group and be remembered, or it is simply introduced again (M-104).
    [Fact]
    public async Task A_pc_silent_since_this_agent_started_is_still_taken_out_by_its_id()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        _nodes.Add(a);
        var silent = a.Store.Add("PC-X", "Windows", "h-x", DeviceKind.Pc, "pc-x");

        Assert.Equal("pc:pc-x", a.Group.RemovalKeyOf(silent));
        Assert.Contains(a.Group.Describe().Pcs, p => p.PcId == "pc-x");
        Assert.Equal(1, await a.Group.RemoveAsync("pc:pc-x", fanOut: false, _cts.Token));
        Assert.Empty(a.Store.List());
        Assert.True(a.Group.RefusesIntroduced("pc-x"));
    }

    // v0.60.2 made group introduction codes pair PCs only, so a linked PC cannot help itself to a phone
    // token. A phone joining the group's other PCs goes through the same introductions and still has to
    // get a phone code: the member that introduces it asks for one on its behalf.
    [Fact]
    public async Task A_phone_is_introduced_to_the_groups_other_pcs_while_pc_offers_pair_only_pcs()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        _nodes.AddRange(new[] { a, b });
        Assert.True((await b.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-b"), _cts.Token);

        var pairingA = new PairingService(a.Store, TimeProvider.System);
        var phone = pairingA.TryPair(pairingA.Begin().Code, "Galaxy S24", "SM-S921N");
        Assert.Equal(PairOutcome.Paired, phone.Outcome);

        // The phone asks A for an introduction to B (GroupSync on the phone): the code pairs it as a phone.
        var introduce = JsonSerializer.SerializeToUtf8Bytes(new GroupIntroduceRequest(MobileProtocol.Schema, "pc-b"), MobileProtocol.Json);
        var (status, json) = await a.Api.HandleRestAsync(Post(GroupPaths.Introduce, phone.Token), introduce, _cts.Token);
        Assert.Equal(200, status);
        var offer = JsonSerializer.Deserialize<PairingOffer>(json, MobileProtocol.Json)!;
        Assert.Equal("pc-b", offer.PcId);
        var (pairStatus, _) = await b.Api.HandleRestAsync(Post("/api/v1/pair", null),
            JsonSerializer.SerializeToUtf8Bytes(new PairRequest(offer.Code, "Galaxy S24", "SM-S921N", DeviceKind.Phone), MobileProtocol.Json), _cts.Token);
        Assert.Equal(200, pairStatus);
        Assert.Contains(b.Store.List(), d => d is { Kind: DeviceKind.Phone, Name: "Galaxy S24", Introduced: true }); // M-105
        Assert.Contains(a.Store.List(), d => d is { Kind: DeviceKind.Phone, Introduced: false }); // A's own code

        // An offer a phone fetches straight from B (to link two of its PCs) pairs a PC only, even if asked
        // for a phone code — and so does one a linked PC fetches without asking for a phone.
        var askPhone = JsonSerializer.SerializeToUtf8Bytes(new GroupOfferRequest(MobileProtocol.Schema, DeviceKind.Phone), MobileProtocol.Json);
        var phoneAtB = b.Store.List().Single(d => d.Kind == DeviceKind.Phone);
        var pairingB = new PairingService(b.Store, TimeProvider.System);
        var otherPhone = pairingB.TryPair(pairingB.Begin().Code, "Pixel", "Pixel 9");
        var (offerStatus, offerJson) = await b.Api.HandleRestAsync(Post(GroupPaths.Offer, otherPhone.Token), askPhone, _cts.Token);
        Assert.Equal(200, offerStatus);
        var pcOnly = JsonSerializer.Deserialize<PairingOffer>(offerJson, MobileProtocol.Json)!;
        var (refused, _) = await b.Api.HandleRestAsync(Post("/api/v1/pair", null),
            JsonSerializer.SerializeToUtf8Bytes(new PairRequest(pcOnly.Code, "Evil", "x", DeviceKind.Phone), MobileProtocol.Json), _cts.Token);
        Assert.Equal(403, refused);

        var pcOffer = await a.Group.IntroduceAsync("pc-b", _cts.Token);
        Assert.NotNull(pcOffer);
        var (refusedToo, _) = await b.Api.HandleRestAsync(Post("/api/v1/pair", null),
            JsonSerializer.SerializeToUtf8Bytes(new PairRequest(pcOffer!.Code, "Evil", "x", DeviceKind.Phone), MobileProtocol.Json), _cts.Token);
        Assert.Equal(403, refusedToo);
        Assert.Equal(new[] { phoneAtB.DeviceId, otherPhone.DeviceId }.OrderBy(x => x),
            b.Store.List().Where(d => d.Kind == DeviceKind.Phone).Select(d => d.DeviceId).OrderBy(x => x));
    }

    // An endpoint whose PC answers with another pcId (say, of a PC already linked) must not take that
    // PC's place: the real link would be dropped and our pairing there deleted.
    [Fact]
    public async Task An_offer_answered_by_a_different_pc_is_not_linked()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        _nodes.AddRange(new[] { a, b });

        var posing = a.Api.CreateOffer()! with { PcId = "pc-x", PcName = "PC-X" };
        var result = await b.Links.LinkWithOfferAsync(posing, _cts.Token);

        Assert.False(result.Linked);
        Assert.Equal("mismatch", result.Error);
        Assert.Null(b.Links.Hub("pc-a"));
        Assert.Null(b.Links.Hub("pc-x"));
        // The pairing it got on A is handed back rather than left behind.
        await Until(() => a.Store.List().All(d => d.Kind != DeviceKind.Pc) ? "gone" : null, _cts.Token);
    }

    // M-71: an old install whose push subscription was dropped is known only by name and model. Taking it
    // out of the group by that key would take the phone it was reinstalled as too — so it goes from here only.
    [Fact]
    public async Task A_phone_known_only_by_name_is_not_removed_group_wide_while_another_of_that_name_is_paired()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        _nodes.Add(a);
        var old = a.Store.Add("S24", "SM-S921N", "h-old");
        var fresh = a.Store.Add("S24", "SM-S921N", "h-new");
        a.Store.SetPushSubscription(fresh.DeviceId, new LocalOpsBot.Core.Push.PushSubscription("https://ntfy.sh/upnew", "k", "a", DateTimeOffset.UtcNow));

        Assert.Null(a.Group.RemovalKeyOf(old));
        Assert.StartsWith("phone:", a.Group.RemovalKeyOf(fresh));

        // Alone with its name, the name key is still how it leaves every PC.
        a.Store.Revoke(fresh.DeviceId);
        Assert.Equal(GroupKeys.PhoneByName("S24", "SM-S921N"), a.Group.RemovalKeyOf(old));
    }

    [Fact]
    public async Task An_alias_set_on_a_tray_or_a_phone_reaches_every_member()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        _nodes.AddRange(new[] { a, b });
        Assert.True((await b.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Hub("pc-b"), _cts.Token);

        // Named on A's tray (M-51): A answers at once and hands it to B in the background.
        Assert.True(a.Group.SetAlias("pc:pc-b", "PC-B", "작업실"));
        Assert.False(a.Group.SetAlias("pc:pc-b", "PC-B", "작업실"));
        Assert.Equal("작업실", await Until(() => b.Group.Aliases.Get("pc:pc-b"), _cts.Token));

        // Named on a phone paired with B only: A takes it from B's group answer on its next sync.
        var pairing = new PairingService(b.Store, TimeProvider.System);
        var phone = pairing.TryPair(pairing.Begin().Code, "Galaxy S24", "SM-S921N");
        var body = JsonSerializer.SerializeToUtf8Bytes(new GroupAliasRequest(MobileProtocol.Schema,
            new[] { new DeviceAlias("pc:pc-a", "PC-A", "거실", DateTimeOffset.UtcNow) }), MobileProtocol.Json);
        var (status, json) = await b.Api.HandleRestAsync(Post(GroupPaths.Alias, phone.Token), body, _cts.Token);
        Assert.Equal(200, status);
        Assert.Equal(1, JsonSerializer.Deserialize<GroupAliasResponse>(json, MobileProtocol.Json)!.Changed);
        Assert.Null(a.Group.Aliases.Get("pc:pc-a"));
        await a.Group.SyncAsync(_cts.Token);
        Assert.Equal("거실", a.Group.Aliases.Get("pc:pc-a"));
        Assert.Contains(a.Group.Describe().Aliases!, e => e is { Key: "pc:pc-b", Alias: "작업실" });

        // Only paired devices may name things, with a well-formed body.
        Assert.Equal(401, (await b.Api.HandleRestAsync(Post(GroupPaths.Alias, "not-a-token"), body, _cts.Token)).Item1);
        Assert.Equal(400, (await b.Api.HandleRestAsync(Post(GroupPaths.Alias, phone.Token), "{}"u8.ToArray(), _cts.Token)).Item1);
    }

    // The field case behind M-59: two PCs linked both ways, and one of them (B) moves to a new address — a
    // then a Quick Tunnel restarted under a new name (gone since M-87; a new DHCP address does the same), while
    // its Tailscale path was missing from A's copy. A can no
    // longer reach B, and could only learn B's new paths from B itself. B still reaches A, so B's presence
    // names its paths and A's link takes them up; before, A showed B as "connecting…" for good.
    [Fact]
    public async Task A_pc_that_moved_is_reached_again_through_the_paths_it_names_in_its_presence()
    {
        var a = await Node.StartAsync("pc-a", _cts.Token);
        var b = await Node.StartAsync("pc-b", _cts.Token);
        _nodes.AddRange(new[] { a, b });
        Assert.True((await b.Links.LinkAsync(PairingLink.Build(a.Api.CreateOffer()!), _cts.Token)).Linked);
        await Until(() => a.Links.Views().FirstOrDefault(v => v is { PcId: "pc-b", Online: true }), _cts.Token);

        // The tray's refresh tries at once: A finds B gone now, not at its next turn (up to 30 s on).
        await b.MoveAsync(_cts.Token);
        Assert.True(a.Links.Views().Single().Online);
        var stale = await a.Links.RetryNowAsync(TimeSpan.FromSeconds(8), _cts.Token);
        Assert.Equal(new DevicesRefreshResult(1, 0), stale);
        Assert.Equal("unreachable", a.Links.Views().Single().Error);
        Assert.DoesNotContain(a.Links.Hub("pc-b")!.Endpoints, e => b.Paths().Contains(e));

        // B's next presence to A (pressed here instead of waiting up to 30 s) carries B's new paths: A takes
        // them and tries at once, well before its own next turn.
        Assert.Equal(new DevicesRefreshResult(1, 1), await b.Links.RetryNowAsync(TimeSpan.FromSeconds(8), _cts.Token));
        var back = Stopwatch.StartNew();
        await Until(() => a.Links.Views().FirstOrDefault(v => v is { PcId: "pc-b", Online: true }), _cts.Token);
        Assert.True(back.Elapsed < HubLinkService.PresenceInterval / 2, $"took {back.Elapsed}");
        Assert.Contains(b.Paths()[0], a.Links.Hub("pc-b")!.Endpoints);

        // A link that is up is left alone, and only a PC reporting about itself is listened to.
        var elsewhere = new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.100.1.2", 47820, false) };
        Assert.False(a.Links.AdoptPaths("pc-b", elsewhere));
        var bAtA = a.Store.List().Single(d => d.Kind == DeviceKind.Pc);
        var phone = new MobileDeviceInfo("phone-1", "Galaxy", "SM-S921N", DateTimeOffset.UtcNow, null);
        Assert.False(a.Group.AdoptPaths(phone, new PresenceReport(1, DeviceKind.Pc, PcId: "pc-b", Endpoints: elsewhere)));
        Assert.False(a.Group.AdoptPaths(bAtA, new PresenceReport(1, DeviceKind.Pc, PcId: "pc-a", Endpoints: elsewhere)));
    }

    private static HttpRequestHead Post(string path, string? token) =>
        new("POST", path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + token });

    private static async Task<T> Until<T>(Func<T?> probe, CancellationToken ct) where T : class
    {
        while (true)
        {
            if (probe() is { } value) return value;
            await Task.Delay(100, ct);
        }
    }

    /// <summary>One PC's Agent pieces on a loopback port.</summary>
    private sealed class Node : IAsyncDisposable
    {
        private readonly string _dir;
        private readonly LiveSnapshotHub _live;
        private readonly DeviceHub _hub;
        private readonly HubStore _hubs;

        private Node(string dir, InMemoryDeviceStore store, DeviceStatusBoard board, LiveSnapshotHub live, DeviceHub hub, HubStore hubs)
        {
            _dir = dir;
            Store = store;
            Board = board;
            _live = live;
            _hub = hub;
            _hubs = hubs;
        }

        public InMemoryDeviceStore Store { get; }
        public DeviceStatusBoard Board { get; }
        public MobileApiServer Api { get; private set; } = null!;
        public HubLinkService Links { get; private set; } = null!;
        public DeviceGroupService Group { get; private set; } = null!;

        /// <summary>The paths this PC's links name in their presence (M-59): its API's, wherever it listens now.</summary>
        public IReadOnlyList<MobileEndpoint> Paths() => Api.Endpoints();

        public static async Task<Node> StartAsync(string pcId, CancellationToken ct)
        {
            var dir = Path.Combine(Path.GetTempPath(), "hb-group-" + Guid.NewGuid().ToString("N"));
            var store = new InMemoryDeviceStore(pcId);
            var board = new DeviceStatusBoard(TimeProvider.System);
            var live = new LiveSnapshotHub(new FakeSampler(), Options.Create(new MobileOptions { Enabled = true }), TimeProvider.System,
                NullLogger<LiveSnapshotHub>.Instance);
            var hub = new DeviceHub(store, board, new NotificationInbox(TimeProvider.System), () => new DeviceStatus("0.35.0"),
                null, pcId, "0.35.0", NullLogger.Instance);
            var node = new Node(dir, store, board, live, hub, new HubStore(dir, NullLogger.Instance, protect: false));
            node.Links = new HubLinkService(node._hubs, store,
                new SystemStatusProbeAdapter(h => new PresenceReport(1, DeviceKind.Pc, "0.35.0", PushHashes: h)),
                TimeProvider.System, NullLogger<HubLinkService>.Instance, allowLoopback: true, live: live, ownPaths: node.Paths);
            node.Group = new DeviceGroupService(node.Links, store, board, new GroupTombstones(TimeProvider.System),
                () => node.Api.CreateOffer(introduction: true), pcId, TimeProvider.System, NullLogger<DeviceGroupService>.Instance);
            await node.ListenAsync(ct);
            await node.Links.StartAsync(ct);
            return node;
        }

        /// <summary>
        /// The API comes back on another port, as a PC does on a new address (once also a restarted Quick Tunnel): the
        /// paths the other PCs keep for this one go stale.
        /// </summary>
        public async Task MoveAsync(CancellationToken ct)
        {
            await Api.StopAsync(CancellationToken.None);
            await ListenAsync(ct);
        }

        private async Task ListenAsync(CancellationToken ct)
        {
            var options = Options.Create(new MobileOptions { Enabled = true, Tailscale = false, BindLoopback = true, Port = FreePort() });
            var api = new MobileApiServer(_live, new PairingService(Store, TimeProvider.System), Store,
                new TailscaleAddressResolver(NullLogger<TailscaleAddressResolver>.Instance),
                new LanAddressResolver(NullLogger<LanAddressResolver>.Instance), options, NullLogger<MobileApiServer>.Instance, deviceHub: _hub);
            api.AttachGroup(Group);
            await api.StartAsync(ct);
            await Until(() => api.CreateOffer(introduction: true), ct);
            Api = api;
        }

        public async ValueTask DisposeAsync()
        {
            await Links.StopAsync(CancellationToken.None);
            await Api.StopAsync(CancellationToken.None);
            Group.Dispose();
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
