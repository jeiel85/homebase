using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Infrastructure.Mobile;
using Microsoft.Extensions.Logging;

namespace LocalOpsBot.Agent.Services.Mobile;

/// <summary>A PC found from a connection code: its identity and the path that answered.</summary>
public sealed record FoundHub(PcInfo Info, MobileEndpoint Endpoint);

/// <summary>
/// What a search came to. <c>Unproven</c>: nothing found, but a device on the tailnet said it is that PC and did not show
/// that it made the code (<see cref="ConnectionProof"/>) — an older version, a used or expired code, or not that PC.
/// </summary>
public sealed record HubSearch(FoundHub? Hub, bool Unproven = false);

/// <summary>
/// Finds the PC a 24-word connection code names (DECISIONS M-30) by asking <c>GET /api/v1/info</c>
/// of every online tailnet peer and every host in this PC's own LAN /24, all at once with short
/// timeouts; when none is the one and the subnet is wider, then of the rest of its /22 (#58). A LAN host is only spoken to over TLS whose certificate SHA-256 starts with the
/// code's 8-byte prefix; a PC answers as the one only when its <c>pcId</c> hashes to the code's tag. A tailnet peer has
/// no such certificate, so it must also prove that it made the code before it is sent the code (#78, M-106).
/// The first match on either path ends the search: pairing then fetches the hub's own path list
/// (LAN first) to use from there on, so waiting out the LAN sweep after a tailnet hit would only
/// cost seconds. When both answer at once, the LAN match wins (what a phone would pick too).
/// </summary>
public sealed class HubFinder
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);
    private const int Parallel = 64;
    private const int WideParallel = 128;
    private const int NearPrefix = 24;

    /// <summary>1,022 hosts: about 12 s when none answers. A wider sweep would outlast the wait and look like a port scan.</summary>
    private const int WidePrefix = 22;

    private readonly Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>> _candidates;
    private readonly Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>>? _wider;
    private readonly ILogger _logger;

    /// <param name="wider">Asked only when none of <paramref name="candidates"/> is the PC.</param>
    public HubFinder(Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>> candidates, ILogger logger,
        Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>>? wider = null)
    {
        _candidates = candidates;
        _logger = logger;
        _wider = wider;
    }

    /// <summary>Candidates from the tailnet and this PC's LAN subnets.</summary>
    public static Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>> NetworkCandidates(
        TailscaleAddressResolver tailscale, LanAddressResolver lan) => code =>
    {
        var list = new List<MobileEndpoint>();
        if (code.LanPinPrefix is not null)
        {
            foreach (var local in lan.FindLanAddresses())
                foreach (var host in LanHosts(local))
                    list.Add(new MobileEndpoint(MobileTransport.Lan, host.ToString(), code.Port, true));
        }
        var self = tailscale.FindTailnetAddresses();
        foreach (var peer in tailscale.FindPeerAddresses().Where(p => !self.Contains(p)))
            list.Add(new MobileEndpoint(MobileTransport.Tailscale, peer.ToString(), code.Port, false));
        return list.DistinctBy(e => (e.Transport, e.Host)).ToList();
    };

    /// <summary>The rest of this PC's LAN subnets, up to a /22, for networks wider than a /24.</summary>
    public static Func<ConnectionCodeData, IReadOnlyList<MobileEndpoint>> WiderLanCandidates(LanAddressResolver lan) => code =>
        code.LanPinPrefix is null
            ? Array.Empty<MobileEndpoint>()
            : lan.FindLanAddresses().SelectMany(WiderLanHosts).Distinct()
                .Select(host => new MobileEndpoint(MobileTransport.Lan, host.ToString(), code.Port, true)).ToList();

    /// <summary>Other hosts of <paramref name="local"/>'s subnet, at most its /24.</summary>
    internal static IEnumerable<IPAddress> LanHosts(LanAddress local) => Hosts(local, NearPrefix);

    /// <summary>What <see cref="LanHosts"/> leaves out of the subnet, at most its /22; empty for a /24 or smaller.</summary>
    internal static IEnumerable<IPAddress> WiderLanHosts(LanAddress local) =>
        local.PrefixLength >= NearPrefix ? [] : Hosts(local, WidePrefix).Except(LanHosts(local));

    private static IEnumerable<IPAddress> Hosts(LanAddress local, int widest)
    {
        var prefix = Math.Max(local.PrefixLength, widest);
        if (prefix >= 31) yield break;
        var self = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(local.Address.GetAddressBytes());
        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        var network = self & mask;
        var size = 1u << (32 - prefix);
        for (var i = 1u; i < size - 1; i++)
        {
            var ip = network + i;
            if (ip == self) continue;
            var bytes = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, ip);
            yield return new IPAddress(bytes);
        }
    }

    public async Task<HubSearch> FindAsync(ConnectionCodeData code, CancellationToken ct)
    {
        var near = await SearchAsync(code, _candidates(code), Parallel, ct);
        if (near.Hub is not null || _wider?.Invoke(code) is not { Count: > 0 } wider) return near;
        var far = await SearchAsync(code, wider, WideParallel, ct);
        return far with { Unproven = far.Hub is null && near.Unproven };
    }

    private async Task<HubSearch> SearchAsync(ConnectionCodeData code, IReadOnlyList<MobileEndpoint> candidates, int parallel, CancellationToken ct)
    {
        _logger.LogInformation("Looking for the PC of a connection code among {Count} addresses.", candidates.Count);
        var found = new ConcurrentBag<FoundHub>();
        var unproven = false;
        using var gate = new SemaphoreSlim(parallel);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var probes = candidates.Select(async ep =>
        {
            try { await gate.WaitAsync(stop.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return; }
            try
            {
                var (hit, proven) = await ProbeAsync(code, ep, stop.Token);
                if (hit is not null && proven)
                {
                    found.Add(hit);
                    stop.Cancel(); // the pairing that follows learns the hub's LAN path anyway
                }
                else if (hit is not null)
                {
                    unproven = true;
                    _logger.LogWarning("{Host} says it is the PC of the connection code but did not prove it; the code was not sent to it.", ep.Host);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            finally { gate.Release(); }
        }).ToList();
        try { await Task.WhenAll(probes); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();

        var hub = found.OrderBy(f => f.Endpoint.Transport == MobileTransport.Lan ? 0 : 1).FirstOrDefault();
        return new HubSearch(hub, hub is null && unproven);
    }

    private static async Task<(FoundHub? Hit, bool Proven)> ProbeAsync(ConnectionCodeData code, MobileEndpoint ep, CancellationToken ct)
    {
        string? pin = null;
        using var handler = new SocketsHttpHandler { ConnectTimeout = ConnectTimeout, UseProxy = false, AllowAutoRedirect = false };
        if (ep.Tls)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, _) =>
            {
                if (cert is null) return false;
                var hex = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
                if (!code.MatchesPin(hex)) return false;
                pin = hex;
                return true;
            };
        }
        // /info is a few hundred bytes; anything that answers with more is not a Homebase PC (#78).
        using var http = new HttpClient(handler) { Timeout = ProbeTimeout, MaxResponseContentBufferSize = 64 * 1024 };
        try
        {
            var json = await http.GetStringAsync(HubClient.Url(ep, "/api/v1/info"), ct);
            var info = JsonSerializer.Deserialize<PcInfo>(json, MobileProtocol.Json);
            // Another service on the port may answer with any JSON: no pcId means not a Homebase PC.
            if (info is null || string.IsNullOrEmpty(info.PcId) || !code.MatchesPcId(info.PcId)) return default;
            // Over TLS the certificate matched the code already.
            return (new FoundHub(info, ep with { CertSha256 = ep.Tls ? pin : null }), ep.Tls || await ProvesAsync(http, code, ep, info.PcId, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or SocketException or IOException)
        {
            return default;
        }
    }

    private static async Task<bool> ProvesAsync(HttpClient http, ConnectionCodeData code, MobileEndpoint ep, string pcId, CancellationToken ct)
    {
        if (!IPAddress.TryParse(ep.Host, out var dialled)) return false;
        var nonce = ConnectionProof.NewNonce();
        try
        {
            using var body = new StringContent(JsonSerializer.Serialize(new PairProofRequest(MobileProtocol.Schema, nonce), MobileProtocol.Json),
                System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(HubClient.Url(ep, ConnectionProof.Path), body, ct);
            if (!response.IsSuccessStatusCode) return false; // 404 from a version before this one: no exception, or anyone could claim to be old
            var answer = JsonSerializer.Deserialize<PairProofResponse>(await response.Content.ReadAsStringAsync(ct), MobileProtocol.Json);
            return ConnectionProof.Matches(answer?.Proof, code.PairingCode, nonce, pcId, dialled);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or SocketException or IOException)
        {
            ct.ThrowIfCancellationRequested();
            return false;
        }
    }
}
