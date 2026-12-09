using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>The screen-control fields of a phone's report (DECISIONS M-93).</summary>
public class ScreenControlPresenceTests
{
    [Theory]
    [InlineData("192.168.45.31", "192.168.45.31")]
    [InlineData("10.0.0.7", "10.0.0.7")]
    [InlineData("172.16.0.1", "172.16.0.1")]
    [InlineData("172.31.255.254", "172.31.255.254")]
    [InlineData(" 192.168.0.2 ", "192.168.0.2")]
    [InlineData("172.32.0.1", null)]      // outside 172.16/12
    [InlineData("8.8.8.8", null)]         // public
    [InlineData("100.127.251.7", null)]   // Tailscale, not LAN
    [InlineData("192.168.1", null)]
    [InlineData("192.168.1.256", null)]
    [InlineData("192.168.1.+1", null)]
    [InlineData("192.168.001.0010", null)]
    [InlineData("fe80::1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_lan_address_must_be_private_ipv4(string? input, string? expected) =>
        Assert.Equal(expected, DeviceAddresses.Lan(input));

    [Theory]
    [InlineData("100.127.251.7", "100.127.251.7")]
    [InlineData("100.64.0.1", "100.64.0.1")]
    [InlineData("100.63.255.255", null)]
    [InlineData("100.128.0.1", null)]
    [InlineData("192.168.45.31", null)]
    public void A_tailnet_address_must_be_in_100_64_slash_10(string input, string? expected) =>
        Assert.Equal(expected, DeviceAddresses.Tailnet(input));

    [Fact]
    public void A_phone_keeps_valid_addresses_and_a_pc_never_carries_them()
    {
        var phone = new PresenceReport(1, DeviceKind.Phone, LanIpv4: "192.168.45.31", TailnetIpv4: "8.8.8.8", AdbEnabled: true).Sanitized();
        Assert.Equal("192.168.45.31", phone.LanIpv4);
        Assert.Null(phone.TailnetIpv4);
        Assert.True(phone.AdbEnabled);

        var pc = new PresenceReport(1, DeviceKind.Pc, LanIpv4: "192.168.45.10", TailnetIpv4: "100.64.0.2", AdbEnabled: true).Sanitized();
        Assert.Null(pc.LanIpv4);
        Assert.Null(pc.TailnetIpv4);
        Assert.Null(pc.AdbEnabled);
    }

    [Fact]
    public void The_status_keeps_the_fields_for_this_pc_but_not_for_other_devices()
    {
        var status = new PresenceReport(1, DeviceKind.Phone, Battery: 50, LanIpv4: "192.168.45.31",
            TailnetIpv4: "100.127.251.7", AdbEnabled: false).Sanitized().ToStatus();
        Assert.Equal("192.168.45.31", status.LanIpv4);
        Assert.Equal("100.127.251.7", status.TailnetIpv4);
        Assert.False(status.AdbEnabled);

        var response = new DevicesResponse(1, new HubEntry("pc", "HOME-PC", "1.0", new DeviceStatus("1.0")),
            new[]
            {
                new DeviceEntry("p1", "Tab", DeviceKind.Phone, "Lenovo TB320FC", null, true, status),
                new DeviceEntry("p2", "Old", DeviceKind.Phone, null, null, false, null),
            });
        var peers = response.ForPeers();
        var shown = peers.Devices[0].Status!;
        Assert.Null(shown.LanIpv4);
        Assert.Null(shown.TailnetIpv4);
        Assert.Null(shown.AdbEnabled);
        Assert.Equal(50, shown.Battery);
        Assert.Null(peers.Devices[1].Status);
        // The original is untouched: the bridge still hands the tray the addresses.
        Assert.Equal("192.168.45.31", response.Devices[0].Status!.LanIpv4);
    }
}
