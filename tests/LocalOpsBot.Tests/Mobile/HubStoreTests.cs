using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>hubs.json (DECISIONS M-29): a Cloudflare path kept from before v0.67.0 never leaves the store (#159, M-87).</summary>
public sealed class HubStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-hubs-" + Guid.NewGuid().ToString("N"));

    private static readonly MobileEndpoint Lan = new(MobileTransport.Lan, "192.168.45.101", 47821, true, new string('a', 64));
    private static readonly MobileEndpoint Tailnet = new(MobileTransport.Tailscale, "100.101.102.103", 47821, false);
    private static readonly MobileEndpoint Tunnel = new("cloudflare", "homebase.example.com", 443, true);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void A_cloudflare_path_in_an_old_file_is_left_out_when_it_is_read()
    {
        var old = new HubStore(_dir, NullLogger.Instance, protect: false);
        old.Upsert(new LinkedHub("pc-a", "A", "dev-1", "token", [Lan, Tailnet], DateTimeOffset.UnixEpoch));
        // What a v0.66 PC wrote: the tunnel path beside the others.
        var path = Path.Combine(_dir, "hubs.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace(
            "\"endpoints\":[", "\"endpoints\":[{\"transport\":\"cloudflare\",\"host\":\"homebase.example.com\",\"port\":443,\"tls\":true},"));
        Assert.Contains("cloudflare", File.ReadAllText(path));

        var hub = Assert.Single(new HubStore(_dir, NullLogger.Instance, protect: false).List());

        Assert.Equal(new[] { Lan, Tailnet }, hub.Endpoints);
        Assert.Equal("token", hub.Token);
    }

    [Fact]
    public void A_cloudflare_path_is_never_stored()
    {
        var store = new HubStore(_dir, NullLogger.Instance, protect: false);
        store.Upsert(new LinkedHub("pc-a", "A", "dev-1", "token", [Tunnel, Lan], DateTimeOffset.UnixEpoch));
        Assert.Equal(new[] { Lan }, Assert.Single(store.List()).Endpoints);

        store.UpdateEndpoints("pc-a", [Tailnet, Tunnel]);
        Assert.Equal(new[] { Tailnet }, Assert.Single(store.List()).Endpoints);
        Assert.DoesNotContain("cloudflare", File.ReadAllText(Path.Combine(_dir, "hubs.json")));
    }
}
