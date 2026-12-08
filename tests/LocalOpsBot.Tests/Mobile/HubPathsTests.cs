using System.Text.Json;
using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>The paths kept for a linked PC (DECISIONS M-29, M-59).</summary>
public class HubPathsTests
{
    private const string Pin = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly MobileEndpoint Lan = new(MobileTransport.Lan, "192.168.45.101", 47820, true, Pin);
    private static readonly MobileEndpoint TsName = new(MobileTransport.Tailscale, "loq-win11.tail1234.ts.net", 47820, false);
    private static readonly MobileEndpoint TsIp = new(MobileTransport.Tailscale, "100.123.134.41", 47820, false);
    /// <summary>The same PC after DHCP handed it another address.</summary>
    private static readonly MobileEndpoint NewLan = new(MobileTransport.Lan, "192.168.45.120", 47820, true, Pin);

    // What happened between two PCs: the 10-minute read came while the other PC's Tailscale was down, and its
    // Tailscale paths were gone from this PC's copy — then its LAN address changed, and nothing was left.
    [Fact]
    public void A_list_read_while_the_pcs_tailscale_was_down_keeps_its_tailscale_paths()
    {
        var known = new[] { Lan, TsName, TsIp };

        var kept = HubPaths.Refresh(new[] { NewLan }, known);

        Assert.Equal(new[] { NewLan, TsName, TsIp }, kept);
    }

    [Fact]
    public void A_list_with_tailscale_paths_is_taken_as_it_is()
    {
        var other = new MobileEndpoint(MobileTransport.Tailscale, "100.64.0.9", 47820, false);
        Assert.Equal(new[] { NewLan, other }, HubPaths.Refresh(new[] { NewLan, other }, new[] { Lan, TsIp }));
        // Nothing to keep: the fresh list as it is.
        Assert.Equal(new[] { Lan }, HubPaths.Refresh(new[] { Lan }, new[] { Lan, NewLan }));
    }

    [Fact]
    public void Only_paths_a_pc_can_really_have_are_taken_from_its_presence()
    {
        var advertised = new[]
        {
            Lan, TsName, TsIp,
            Lan with { CertSha256 = null },                                       // LAN without its pin
            Lan with { Host = "8.8.8.8" },                                        // LAN that isn't private
            Lan with { Tls = false },                                             // LAN in the clear
            TsIp with { Host = "203.0.113.7" },                                   // "Tailscale" on the internet, plain HTTP
            TsName with { Host = "evil.example.com" },                            // "Tailscale" name off the tailnet
            new MobileEndpoint("cloudflare", "new-name.trycloudflare.com", 443, true), // an older PC's tunnel (M-87)
            new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", 47820, false), // this PC's own Agent
            new MobileEndpoint("carrier-pigeon", "coop", 1, false),
            TsIp with { Port = 0 },
            TsIp,                                                                 // a repeat
        };

        Assert.Equal(new[] { Lan, TsName, TsIp }, HubPaths.Usable(advertised));
        Assert.Empty(HubPaths.Usable(null));
    }

    [Fact]
    public void At_most_eight_paths_are_taken()
    {
        var many = Enumerable.Range(1, 12).Select(i => new MobileEndpoint(MobileTransport.Tailscale, $"100.100.0.{i}", 47820, false)).ToList();
        Assert.Equal(HubPaths.MaxAdvertised, HubPaths.Usable(many).Count);
    }

    [Fact]
    public void An_entry_with_missing_fields_from_the_wire_is_skipped()
    {
        var report = JsonSerializer.Deserialize<PresenceReport>(
            """{"schema":1,"kind":"pc","pcId":"pc-b","endpoints":[{"transport":"tailscale","host":"100.123.134.41","port":47820,"tls":false},{"transport":null,"host":null}]}""",
            MobileProtocol.Json)!;
        Assert.Equal(new[] { TsIp }, HubPaths.Usable(report.Sanitized().Endpoints));
    }

    // hubs.json written before v0.67.0 can still hold a Cloudflare path; the live view must not open it with
    // the linked PC's token (DECISIONS M-87).
    [Fact]
    public void The_live_view_never_tries_a_stored_cloudflare_path()
    {
        var tunnel = new MobileEndpoint("cloudflare", "old-name.trycloudflare.com", 443, true);
        var hub = new LinkedHub("pc-b", "PC-B", "dev-1", "token", new[] { tunnel, Lan, TsIp }, DateTimeOffset.UnixEpoch);

        Assert.Equal(new[] { Lan, TsIp }, HubLiveSession.PathsToTry(hub, allowLoopback: false));
        Assert.Empty(HubLiveSession.PathsToTry(hub with { Endpoints = new[] { tunnel } }, allowLoopback: false));
    }

    [Fact]
    public void The_live_view_tries_loopback_only_where_it_is_allowed()
    {
        var loop = new MobileEndpoint(MobileTransport.Loopback, "127.0.0.1", 47820, false);
        var hub = new LinkedHub("pc-b", "PC-B", "dev-1", "token", new[] { loop }, DateTimeOffset.UnixEpoch);

        Assert.Empty(HubLiveSession.PathsToTry(hub, allowLoopback: false));
        Assert.Equal(new[] { loop }, HubLiveSession.PathsToTry(hub, allowLoopback: true));
    }
}

public class PresencePathsTests
{
    private static readonly MobileEndpoint Ts = new(MobileTransport.Tailscale, "100.123.134.41", 47820, false);

    [Fact]
    public void A_pc_names_its_paths_and_a_phone_does_not()
    {
        Assert.Equal(new[] { Ts }, new PresenceReport(1, DeviceKind.Pc, Endpoints: new[] { Ts }).Sanitized().Endpoints);
        Assert.Null(new PresenceReport(1, DeviceKind.Phone, Endpoints: new[] { Ts }).Sanitized().Endpoints);
        var tooMany = Enumerable.Repeat(Ts, PresenceReport.MaxEndpoints + 1).ToList();
        Assert.Null(new PresenceReport(1, DeviceKind.Pc, Endpoints: tooMany).Sanitized().Endpoints);
        // Not a reason to refuse the report (M-46): the rest of it still counts.
        Assert.Null(PresenceReport.Validate(new PresenceReport(1, DeviceKind.Pc, CpuPct: 12, Endpoints: tooMany)));
    }

    [Fact]
    public void An_older_hub_reads_a_presence_with_paths_as_before()
    {
        var json = JsonSerializer.Serialize(new PresenceReport(1, DeviceKind.Pc, CpuPct: 12, PcId: "pc-b", Endpoints: new[] { Ts }), MobileProtocol.Json);
        Assert.Contains("\"endpoints\":[", json);
        // Without the field, as an Agent before v0.45.0 sends it, nothing changes.
        var old = JsonSerializer.Serialize(new PresenceReport(1, DeviceKind.Pc, CpuPct: 12, PcId: "pc-b"), MobileProtocol.Json);
        Assert.DoesNotContain("endpoints", old);
    }
}
