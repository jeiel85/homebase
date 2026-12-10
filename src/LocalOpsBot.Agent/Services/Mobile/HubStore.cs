using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LocalOpsBot.Core.Mobile;
using Microsoft.Extensions.Logging;

namespace LocalOpsBot.Agent.Services.Mobile;

/// <summary>A hub PC this PC paired with as a device (DECISIONS M-29).</summary>
public sealed record LinkedHub(
    string PcId,
    string PcName,
    string DeviceId,
    string Token,
    IReadOnlyList<MobileEndpoint> Endpoints,
    DateTimeOffset LinkedAt);

/// <summary>
/// <c>hubs.json</c> next to the device store (same SYSTEM/Administrators ACL). Tokens are stored
/// DPAPI-encrypted (LocalMachine scope), so a copied file is useless on another machine.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class HubStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Homebase.HubLink.v1");

    private sealed record Row(string PcId, string PcName, string DeviceId, string TokenProtected,
        List<MobileEndpoint> Endpoints, DateTimeOffset LinkedAt);

    private readonly string _path;
    private readonly ILogger _logger;
    private readonly bool _protect;
    private readonly object _gate = new();
    private List<LinkedHub> _hubs;

    public HubStore(string directory, ILogger logger, bool protect = true)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "hubs.json");
        _logger = logger;
        _protect = protect;
        _hubs = Load();
    }

    public IReadOnlyList<LinkedHub> List()
    {
        lock (_gate) return _hubs.ToList();
    }

    public void Upsert(LinkedHub hub)
    {
        lock (_gate)
        {
            _hubs.RemoveAll(h => h.PcId == hub.PcId);
            _hubs.Add(hub with { Endpoints = Known(hub.Endpoints) });
            Save();
        }
    }

    /// <summary>
    /// The paths of the kinds a PC can still have (LAN, Tailscale, and loopback for tests). A <c>cloudflare</c> path kept
    /// from before v0.67.0 (DECISIONS M-87), or any kind this version doesn't know, never leaves the store, so a reader
    /// that forgets <see cref="HubPaths.Usable"/> can't send a PC's token along it (#159).
    /// </summary>
    internal static List<MobileEndpoint> Known(IEnumerable<MobileEndpoint?>? endpoints) =>
        (endpoints ?? []).OfType<MobileEndpoint>()
            .Where(e => e.Transport is MobileTransport.Lan or MobileTransport.Tailscale or MobileTransport.Loopback)
            .ToList();

    public void UpdateEndpoints(string pcId, IReadOnlyList<MobileEndpoint> endpoints)
    {
        endpoints = Known(endpoints);
        lock (_gate)
        {
            var i = _hubs.FindIndex(h => h.PcId == pcId);
            if (i < 0 || _hubs[i].Endpoints.SequenceEqual(endpoints)) return;
            _hubs[i] = _hubs[i] with { Endpoints = endpoints.ToList() };
            Save();
        }
    }

    public bool Remove(string pcId)
    {
        lock (_gate)
        {
            var removed = _hubs.RemoveAll(h => h.PcId == pcId) > 0;
            if (removed) Save();
            return removed;
        }
    }

    private List<LinkedHub> Load()
    {
        if (!File.Exists(_path)) return new();
        try
        {
            var rows = JsonSerializer.Deserialize<List<Row>>(File.ReadAllText(_path), MobileProtocol.Json) ?? new();
            var list = new List<LinkedHub>();
            var dropped = 0;
            foreach (var r in rows)
            {
                if (r is null) continue;
                try
                {
                    var known = Known(r.Endpoints);
                    dropped += (r.Endpoints?.Count ?? 0) - known.Count;
                    list.Add(new LinkedHub(r.PcId, r.PcName, r.DeviceId, Unprotect(r.TokenProtected), known, r.LinkedAt));
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    _logger.LogWarning("Linked PC {Name}: its token can't be decrypted on this machine; link it again.", r.PcName);
                }
            }
            if (dropped > 0)
                _logger.LogInformation("hubs.json: left out {Count} path(s) of a kind this version no longer uses (cloudflare, M-87).", dropped);
            return list;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Starting empty keeps the Agent up, but the next save would overwrite the original: move it
            // aside first, as the device store does with state.json, so the links can still be recovered.
            var aside = $"{_path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            try
            {
                File.Move(_path, aside);
                _logger.LogError(ex, "hubs.json is unreadable; kept it as {Aside} and started with no linked PCs.", aside);
            }
            catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "hubs.json is unreadable and could not be moved aside ({Error}); starting with no linked PCs.",
                    moveEx.Message);
            }
            return new();
        }
    }

    private void Save()
    {
        var rows = _hubs.Select(h => new Row(h.PcId, h.PcName, h.DeviceId, Protect(h.Token), h.Endpoints.ToList(), h.LinkedAt)).ToList();
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rows, MobileProtocol.Json));
        File.Move(tmp, _path, overwrite: true);
    }

    private string Protect(string token) => _protect
        ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.LocalMachine))
        : "plain:" + token;

    private string Unprotect(string stored) => stored.StartsWith("plain:", StringComparison.Ordinal) && !_protect
        ? stored["plain:".Length..]
        : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.LocalMachine));
}
