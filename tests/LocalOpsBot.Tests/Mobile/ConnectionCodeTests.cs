using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using LocalOpsBot.Agent.Services;
using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Core.Notifications;
using LocalOpsBot.Infrastructure.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

public class ConnectionCodeTests
{
    private const string Pin = "3f6c1b1e8f0d4a7b9c2e5d8a1b4c7e0f3a6d9c2b5e8f1a4d7c0b3e6f9a2d5c8b";

    private static PairingOffer Offer(string pcId = "6f1c0d2e9b8a4c7d", string? code = null) => new(1, pcId, "HOME-PC",
        Array.Empty<string>(), 47820, code ?? PairingService.Base64Url(Enumerable.Range(1, 16).Select(i => (byte)i).ToArray()),
        DateTimeOffset.UtcNow.AddMinutes(5), new[]
        {
            new MobileEndpoint(MobileTransport.Lan, "192.168.45.101", 47821, true, Pin),
            new MobileEndpoint(MobileTransport.Tailscale, "100.101.102.103", 47821, false),
        });

    [Fact]
    public void Matches_the_official_bip39_vectors()
    {
        // Trezor test vectors (bitcoin/bips BIP-0039), 256-bit entropy.
        Assert.Equal(string.Join(' ', Enumerable.Repeat("abandon", 23).Append("art")), ConnectionCode.EncodeBytes(new byte[32]));
        Assert.Equal(string.Join(' ', Enumerable.Repeat("zoo", 23).Append("vote")),
            ConnectionCode.EncodeBytes(Enumerable.Repeat((byte)0xff, 32).ToArray()));
        Assert.Equal(2048, ConnectionCode.WordList.Count);
    }

    [Fact]
    public void A_code_round_trips_what_another_pc_needs()
    {
        var offer = Offer();
        var words = ConnectionCode.Encode(offer)!;
        Assert.Equal(24, words.Split(' ').Length);

        var data = ConnectionCode.TryDecode(words)!;

        Assert.True(data.MatchesPcId("6f1c0d2e9b8a4c7d"));
        Assert.False(data.MatchesPcId("someone-else"));
        Assert.True(data.MatchesPin(Pin));
        Assert.False(data.MatchesPin(new string('0', 64)));
        Assert.Equal(47821, data.Port);
        Assert.Equal(offer.Code, data.PairingCode);
    }

    [Fact]
    public void Pasted_text_may_be_numbered_upper_case_and_wrapped()
    {
        var words = ConnectionCode.Encode(Offer())!.Split(' ');
        var messy = string.Join("\r\n", Enumerable.Range(0, 4).Select(row =>
            string.Join("  ", Enumerable.Range(row * 6, 6).Select(i => $"{i + 1,2}. {words[i].ToUpperInvariant()}"))));
        Assert.NotNull(ConnectionCode.TryDecode(messy));
    }

    [Fact]
    public void A_wrong_or_missing_word_is_refused()
    {
        var words = ConnectionCode.Encode(Offer())!.Split(' ');
        Assert.Null(ConnectionCode.TryDecode(string.Join(' ', words.Take(23))));
        var swapped = (string[])words.Clone();
        (swapped[3], swapped[4]) = (swapped[4], swapped[3]);
        if (swapped[3] != swapped[4]) Assert.Null(ConnectionCode.TryDecode(string.Join(' ', swapped)));
        Assert.Null(ConnectionCode.TryDecode(string.Join(' ', words.Take(23).Append("notaword"))));
        Assert.Null(ConnectionCode.TryDecode("https://jeiel85.github.io/homebase/pair/#abc"));
    }

    [Fact]
    public void Without_a_lan_path_the_code_carries_no_pin()
    {
        var offer = Offer() with { Endpoints = new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", 47820, false) } };
        var data = ConnectionCode.TryDecode(ConnectionCode.Encode(offer))!;
        Assert.Null(data.LanPinPrefix);
        Assert.Equal(47820, data.Port);
    }

    [Theory]
    [InlineData("192.168.45.101", 24, 253)]   // the /24 minus network, broadcast and itself
    [InlineData("10.0.5.20", 16, 253)]        // a wider subnet is cut to this PC's /24
    [InlineData("192.168.1.10", 30, 1)]       // a /30 has two hosts, one of them is us
    public void Lan_search_stays_within_this_pcs_slash_24(string ip, int prefix, int expected)
    {
        var hosts = HubFinder.LanHosts(new LanAddress(IPAddress.Parse(ip), prefix)).ToList();
        Assert.Equal(expected, hosts.Count);
        Assert.DoesNotContain(IPAddress.Parse(ip), hosts);
        var self = IPAddress.Parse(ip).GetAddressBytes();
        Assert.All(hosts, h => Assert.Equal(self[..3], h.GetAddressBytes()[..3]));
    }

    [Theory]
    [InlineData("192.168.45.101", 24, 0)]     // nothing beyond a /24
    [InlineData("10.0.5.20", 23, 256)]        // 10.0.4.1 – 10.0.4.255 and this /24's 10.0.5.0
    [InlineData("10.0.5.20", 16, 768)]        // a /22 at most
    public void The_wider_lan_search_adds_the_rest_of_the_slash_22(string ip, int prefix, int expected)
    {
        var local = new LanAddress(IPAddress.Parse(ip), prefix);
        var wider = HubFinder.WiderLanHosts(local).ToList();
        Assert.Equal(expected, wider.Count);
        Assert.Empty(wider.Intersect(HubFinder.LanHosts(local)));
        Assert.DoesNotContain(IPAddress.Parse(ip), wider);
    }

    [Fact]
    public void Online_tailnet_peers_are_read_from_tailscale_status()
    {
        const string json = """
            {"Self":{"DNSName":"me.ts.net."},"Peer":{
              "a":{"Online":true,"TailscaleIPs":["100.118.80.77","fd7a:115c:a1e0::eb37:504e"]},
              "b":{"Online":false,"TailscaleIPs":["100.91.54.15"]},
              "c":{"Online":true,"TailscaleIPs":["100.103.212.64"]}}}
            """;
        Assert.Equal(new[] { "100.118.80.77", "100.103.212.64" },
            TailscaleAddressResolver.ParsePeerAddresses(json).Select(a => a.ToString()));
    }
}

/// <summary>DECISIONS M-30 end to end on loopback: the 24 words alone link PC B to PC A.</summary>
public class ConnectionCodeEndToEndTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-code-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task The_words_alone_find_the_pc_and_link_to_it()
    {
        var port = FreePort();
        var options = Options.Create(new MobileOptions { Enabled = true, Tailscale = false, BindLoopback = true, Port = port });
        var storeA = new InMemoryDeviceStore("pc-a");
        var pairingA = new PairingService(storeA, TimeProvider.System);
        var api = new MobileApiServer(
            new LiveSnapshotHub(new FakeSampler(), options, TimeProvider.System, NullLogger<LiveSnapshotHub>.Instance),
            pairingA, storeA, new TailscaleAddressResolver(NullLogger<TailscaleAddressResolver>.Instance),
            new LanAddressResolver(NullLogger<LanAddressResolver>.Instance), options, NullLogger<MobileApiServer>.Instance,
            deviceHub: new DeviceHub(storeA, new DeviceStatusBoard(TimeProvider.System), new NotificationInbox(TimeProvider.System),
                () => new DeviceStatus("0.24.0"), null, "HUB-A", "0.24.0", NullLogger.Instance));

        // Stand-in for the LAN/tailnet sweep: a few dead addresses and the hub's loopback path.
        var finder = new HubFinder(code => new[]
        {
            new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", FreePort(), false),
            new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", code.Port, false),
        }, NullLogger.Instance);
        var links = new HubLinkService(new HubStore(_dir, NullLogger.Instance, protect: false), new InMemoryDeviceStore("pc-b"),
            new SystemStatusProbeAdapter(h => new PresenceReport(1, DeviceKind.Pc, "0.24.0", PushHashes: h)),
            TimeProvider.System, NullLogger<HubLinkService>.Instance, allowLoopback: true, finder: finder);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await api.StartAsync(cts.Token);
        await links.StartAsync(cts.Token);
        try
        {
            PairingOffer? offer = null;
            while ((offer = api.CreateOffer()) is null) await Task.Delay(100, cts.Token);
            var words = ConnectionCode.Encode(offer)!;

            var result = await links.LinkAsync(words, cts.Token);

            Assert.True(result.Linked, result.Message);
            Assert.Equal(DeviceKind.Pc, Assert.Single(storeA.List()).Kind);
            while (!links.Views().Any(v => v.Online)) await Task.Delay(100, cts.Token);
            Assert.Equal("HUB-A", links.Views().Single().PcName);

            // Single use, like the QR: the same words can't pair a second time.
            var again = await links.LinkAsync(words, cts.Token);
            Assert.False(again.Linked);
        }
        finally
        {
            await links.StopAsync(CancellationToken.None);
            await api.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Another_service_answering_on_the_port_does_not_break_the_search()
    {
        // Something else on a probed address answers 200 with JSON that has no pcId.
        var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var otherPort = ((IPEndPoint)other.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                using var c = await other.AcceptTcpClientAsync(cts.Token);
                var s = c.GetStream();
                await s.ReadAsync(new byte[4096], cts.Token);
                await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"u8.ToArray(), cts.Token);
            }
        });
        try
        {
            var code = ConnectionCode.TryDecode(ConnectionCode.Encode(new PairingOffer(1, "pc-z", "Z", Array.Empty<string>(), 1,
                PairingService.Base64Url(new byte[16]), DateTimeOffset.UtcNow.AddMinutes(5),
                new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", otherPort, false) })))!;
            var finder = new HubFinder(_ => new[] { new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", otherPort, false) },
                NullLogger.Instance);

            Assert.Equal(new HubSearch(null), await finder.FindAsync(code, cts.Token)); // no exception, simply not found
        }
        finally
        {
            cts.Cancel();
            other.Stop();
        }
    }

    [Fact]
    public async Task A_tailnet_match_ends_the_search_without_waiting_for_slow_lan_hosts()
    {
        // The PC answers on its tailnet address; a LAN host takes the connection but never replies.
        var hub = new TcpListener(IPAddress.Loopback, 0);
        hub.Start();
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start(); // never accepted: the probe would wait its full ProbeTimeout
        var hubPort = ((IPEndPoint)hub.LocalEndpoint).Port;
        var silentPort = ((IPEndPoint)silent.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var info = "{\"schema\":1,\"protocol\":1,\"pcId\":\"pc-z\",\"pcName\":\"Z\",\"agentVersion\":\"0.30.0\",\"os\":\"Windows\"}"u8.ToArray();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                using var c = await hub.AcceptTcpClientAsync(cts.Token);
                var s = c.GetStream();
                var request = await ReadRequestAsync(s, cts.Token);
                var answer = request.StartsWith("POST " + ConnectionProof.Path)
                    ? JsonSerializer.SerializeToUtf8Bytes(new PairProofResponse(1, ConnectionProof.Compute(PairingService.Base64Url(new byte[16]),
                        JsonSerializer.Deserialize<PairProofRequest>(request[request.IndexOf('{')..], MobileProtocol.Json)!.Nonce, "pc-z", IPAddress.Loopback)), MobileProtocol.Json)
                    : info;
                await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {answer.Length}\r\nConnection: close\r\n\r\n"), cts.Token);
                await s.WriteAsync(answer, cts.Token);
            }
        });
        try
        {
            var code = ConnectionCode.TryDecode(ConnectionCode.Encode(new PairingOffer(1, "pc-z", "Z", Array.Empty<string>(), 1,
                PairingService.Base64Url(new byte[16]), DateTimeOffset.UtcNow.AddMinutes(5),
                new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", hubPort, false) })))!;
            var finder = new HubFinder(_ => new[]
            {
                new MobileEndpoint(MobileTransport.Lan, "127.0.0.1", silentPort, false),
                new MobileEndpoint(MobileTransport.Tailscale, "127.0.0.1", hubPort, false),
            }, NullLogger.Instance);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var found = (await finder.FindAsync(code, cts.Token)).Hub;

            Assert.NotNull(found);
            Assert.Equal(MobileTransport.Tailscale, found.Endpoint.Transport);
            Assert.True(watch.Elapsed < HubFinder.ProbeTimeout - TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        }
        finally
        {
            cts.Cancel();
            hub.Stop();
            silent.Stop();
        }
    }

    /// <summary>Head and body of one small request, which may come in more than one read.</summary>
    private static async Task<string> ReadRequestAsync(Stream s, CancellationToken ct)
    {
        var text = "";
        var buffer = new byte[4096];
        while (true)
        {
            var n = await s.ReadAsync(buffer, ct);
            text += System.Text.Encoding.UTF8.GetString(buffer, 0, n);
            var head = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (n == 0) return text;
            if (head < 0) continue;
            var length = System.Text.RegularExpressions.Regex.Match(text[..head], @"(?i)content-length:\s*(\d+)");
            if (text.Length - head - 4 >= (length.Success ? int.Parse(length.Groups[1].Value) : 0)) return text;
        }
    }

    /// <summary>
    /// #78: a tailnet device that poses as the PC a code names must not be sent the code — neither when it can't answer the
    /// challenge (which is also what a version before v0.74.6 does), nor when it passes every request on to the real PC.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_device_posing_as_the_pc_is_never_sent_the_code(bool relaysToTheRealPc)
    {
        var port = FreePort();
        var options = Options.Create(new MobileOptions { Enabled = true, Tailscale = false, BindLoopback = true, Port = port });
        var store = new InMemoryDeviceStore("pc-a");
        var api = new MobileApiServer(
            new LiveSnapshotHub(new FakeSampler(), options, TimeProvider.System, NullLogger<LiveSnapshotHub>.Instance),
            new PairingService(store, TimeProvider.System), store, new TailscaleAddressResolver(NullLogger<TailscaleAddressResolver>.Instance),
            new LanAddressResolver(NullLogger<LanAddressResolver>.Instance), options, NullLogger<MobileApiServer>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await api.StartAsync(cts.Token);

        // The impostor has an address of its own, as every tailnet device does.
        var impostorAt = IPAddress.Parse("127.0.0.2");
        var impostor = new TcpListener(impostorAt, 0);
        impostor.Start();
        var impostorPort = ((IPEndPoint)impostor.LocalEndpoint).Port;
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                using var c = await impostor.AcceptTcpClientAsync(cts.Token);
                var s = c.GetStream();
                var request = await ReadRequestAsync(s, cts.Token);
                seen.Enqueue(request);
                if (!relaysToTheRealPc && !request.StartsWith("GET /api/v1/info"))
                {
                    await s.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), cts.Token);
                    continue;
                }
                using var real = new TcpClient();
                await real.ConnectAsync(IPAddress.Loopback, port, cts.Token);
                await real.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(request), cts.Token);
                await real.GetStream().CopyToAsync(s, cts.Token);
            }
        });
        var viaImpostor = new MobileEndpoint(MobileTransport.Loopback, impostorAt.ToString(), impostorPort, false);
        var direct = new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", port, false);
        var candidates = new[] { viaImpostor };
        var links = new HubLinkService(new HubStore(_dir, NullLogger.Instance, protect: false), new InMemoryDeviceStore("pc-b"),
            new SystemStatusProbeAdapter(h => new PresenceReport(1, DeviceKind.Pc, "0.74.6", PushHashes: h)),
            TimeProvider.System, NullLogger<HubLinkService>.Instance, allowLoopback: true,
            finder: new HubFinder(_ => candidates, NullLogger.Instance));
        await links.StartAsync(cts.Token);
        try
        {
            PairingOffer? offer = null;
            while ((offer = api.CreateOffer()) is null) await Task.Delay(100, cts.Token);
            var words = ConnectionCode.Encode(offer)!;

            var result = await links.LinkAsync(words, cts.Token);

            Assert.False(result.Linked);
            Assert.Equal("unproven", result.Error);
            Assert.Contains(seen, r => r.StartsWith("POST " + ConnectionProof.Path)); // it was asked
            Assert.DoesNotContain(seen, r => r.Contains(offer.Code));
            Assert.Empty(store.List());

            // With the real PC in reach too, the same words still link to it: the impostor neither ends the search nor uses the code up.
            candidates = [viaImpostor, direct];
            result = await links.LinkAsync(words, cts.Token);
            Assert.True(result.Linked, result.Message);
            Assert.DoesNotContain(seen, r => r.Contains(offer.Code));
        }
        finally
        {
            await links.StopAsync(CancellationToken.None);
            await api.StopAsync(CancellationToken.None);
            cts.Cancel();
            impostor.Stop();
        }
    }

    [Fact]
    public void The_proof_needs_the_code_on_the_screen_and_does_not_use_it_up()
    {
        var time = new ManualTimeProvider();
        var pairing = new PairingService(new InMemoryDeviceStore("pc-a"), time);
        var at = IPAddress.Parse("100.64.0.5");
        var nonce = ConnectionProof.NewNonce();
        Assert.True(ConnectionProof.IsNonce(nonce));
        Assert.False(ConnectionProof.IsNonce(null));
        Assert.False(ConnectionProof.IsNonce(nonce[..20] + "\nx")); // nothing that could shift the signed fields
        Assert.Null(pairing.Prove(nonce, at));

        var (code, _) = pairing.Begin();
        var proof = pairing.Prove(nonce, at);
        Assert.True(ConnectionProof.Matches(proof, code, nonce, "pc-a", at));
        Assert.True(ConnectionProof.Matches(proof, code, nonce, "pc-a", at.MapToIPv6()));
        Assert.False(ConnectionProof.Matches(proof, code, nonce, "pc-a", IPAddress.Parse("100.64.0.9")));
        Assert.False(ConnectionProof.Matches(proof, code, ConnectionProof.NewNonce(), "pc-a", at));
        Assert.False(ConnectionProof.Matches(proof, "another-code", nonce, "pc-a", at));
        Assert.False(ConnectionProof.Matches(null, code, nonce, "pc-a", at));
        Assert.Equal(PairOutcome.Paired, pairing.TryPair(code, "PC-B", "Windows", DeviceKind.Pc, "pc-b").Outcome);
        Assert.Null(pairing.Prove(nonce, at)); // used

        pairing.Begin();
        time.Advance(PairingService.CodeLifetime + TimeSpan.FromSeconds(1));
        Assert.Null(pairing.Prove(nonce, at)); // expired
    }

    [Fact]
    public async Task Own_code_and_mistyped_words_get_clear_answers()
    {
        var store = new InMemoryDeviceStore("pc-a");
        var links = new HubLinkService(new HubStore(_dir, NullLogger.Instance, protect: false), store,
            new SystemStatusProbeAdapter(_ => new PresenceReport(1, DeviceKind.Pc)), TimeProvider.System,
            NullLogger<HubLinkService>.Instance, allowLoopback: true,
            finder: new HubFinder(_ => Array.Empty<MobileEndpoint>(), NullLogger.Instance));
        var own = new PairingOffer(1, "pc-a", "ME", Array.Empty<string>(), 47820, PairingService.Base64Url(new byte[16]),
            DateTimeOffset.UtcNow.AddMinutes(5), new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", 47820, false) });
        var other = own with { PcId = "pc-z" };

        Assert.Equal("self", (await links.LinkAsync(ConnectionCode.Encode(own)!, default)).Error);
        Assert.Equal("invalid_code", (await links.LinkAsync("abandon ability able about above absent absorb", default)).Error);
        Assert.Equal("not_found", (await links.LinkAsync(ConnectionCode.Encode(other)!, default)).Error);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
