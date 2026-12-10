using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Tray.Dashboard;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// The dashboard's device list: a PC linked both ways (M-47) is one entry, and its live view comes the way
/// that answers now — this PC's link while it is up, else that PC sharing its view here.
/// </summary>
public sealed class DashboardDeviceListTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 9, 0, 0, TimeSpan.Zero);

    private static DeviceOverview Overview(IEnumerable<LinkedHubView> hubs, params DeviceEntry[] here) =>
        new(new DevicesResponse(1, new HubEntry("pc-self", "HERE", "0.42.2", new DeviceStatus()), here), hubs.ToList());

    private static LinkedHubView Hub(string pcId, string name, bool online, params DeviceEntry[] devices) =>
        new(pcId, name, online, online ? Now : null, online ? new DeviceStatus(CpuPct: 10) : null, devices, null);

    private static DeviceEntry Pc(string deviceId, string name, string? pcId, bool online) =>
        new(deviceId, name, DeviceKind.Pc, null, Now, online, online ? new DeviceStatus(CpuPct: 20) : null, pcId);

    private static DeviceEntry Phone(string deviceId, string name) =>
        new(deviceId, name, DeviceKind.Phone, "SM-S921N", Now, true, null);

    private static IReadOnlyList<DeviceItem> Others(DeviceOverview o) =>
        DeviceList.Build(o, "HERE").Where(i => i.Role != DeviceRole.Self).ToList();

    [Fact]
    public void A_pc_linked_both_ways_is_one_entry_viewed_through_this_pcs_link_while_it_is_up()
    {
        var items = Others(Overview(new[] { Hub("pc-loq", "DESKTOP-V0JCEPJ", online: true) },
            Pc("d1", "DESKTOP-V0JCEPJ", "pc-loq", online: true), Phone("p1", "S24")));

        var pc = Assert.Single(items, i => i.IsPc);
        Assert.Equal("hub:pc-loq", pc.Key);
        Assert.Equal(DeviceRole.Hub, pc.Role);
        Assert.Equal(LiveTarget.Hub("pc-loq"), pc.LiveTarget);
        Assert.True(pc.TwoWay);
        Assert.Single(items, i => !i.IsPc);
    }

    [Fact]
    public void While_this_pcs_link_does_not_get_through_the_pc_shares_its_view_here_under_the_same_key()
    {
        var items = Others(Overview(new[] { Hub("pc-loq", "DESKTOP-V0JCEPJ", online: false) },
            Pc("d1", "DESKTOP-V0JCEPJ", "pc-loq", online: true)));

        var pc = Assert.Single(items);
        Assert.Equal("hub:pc-loq", pc.Key);
        Assert.Equal(DeviceRole.LinkedHere, pc.Role);
        Assert.Equal(LiveTarget.Device("d1"), pc.LiveTarget);
        Assert.True(pc.Online);
        Assert.Equal(20, pc.Status?.CpuPct);
        Assert.Equal("pc:pc-loq", pc.AliasKey);
    }

    [Fact]
    public void Both_ways_down_it_waits_on_this_pcs_link()
    {
        var pc = Assert.Single(Others(Overview(new[] { Hub("pc-loq", "LOQ", online: false) }, Pc("d1", "LOQ", "pc-loq", online: false))));
        Assert.Equal(DeviceRole.Hub, pc.Role);
        Assert.False(pc.Online);
    }

    [Fact]
    public void One_way_links_keep_their_role()
    {
        var items = Others(Overview(new[] { Hub("pc-a", "A", online: true) }, Pc("d1", "B", "pc-b", online: true)));

        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.Key == "hub:pc-a" && i.Role == DeviceRole.Hub && !i.TwoWay);
        // Keyed by pcId, so it keeps its key when this PC's link to it comes up later.
        Assert.Contains(items, i => i.Key == "hub:pc-b" && i.Role == DeviceRole.LinkedHere && !i.TwoWay);
    }

    [Fact]
    public void Two_pcs_of_the_same_name_both_show()
    {
        var items = Others(Overview(new[] { Hub("pc-a", "OFFICE", online: true) }, Pc("d1", "OFFICE", "pc-b", online: true)));
        Assert.Equal(new[] { "hub:pc-a", "hub:pc-b" }, items.Select(i => i.Key).OrderBy(k => k));
    }

    [Fact]
    public void A_pc_seen_through_another_pc_is_not_listed_again()
    {
        var items = Others(Overview(
            new[] { Hub("pc-a", "A", online: true, Pc("x-b", "B", "pc-b", online: true), Pc("x-self", "HERE", "pc-self", online: true)) },
            Pc("d1", "A", "pc-a", online: true), Pc("d2", "B", "pc-b", online: true)));

        Assert.Equal(new[] { "A", "B" }, items.Select(i => i.Name).OrderBy(n => n));
        Assert.DoesNotContain(items, i => i.Role == DeviceRole.ViaHub);
    }

    [Fact]
    public void A_reinstalled_phone_shows_as_its_new_pairing_not_the_old_one_listed_first()
    {
        // M-71: the store lists the old install first (paired first); it went quiet a day before.
        var old = new DeviceEntry("old", "S24", DeviceKind.Phone, "SM-S921N", Now.AddDays(-1), false, null);
        var fresh = new DeviceEntry("new", "S24", DeviceKind.Phone, "SM-S921N", Now, true, null);
        var phone = Assert.Single(Others(Overview(Array.Empty<LinkedHubView>(), old, fresh)));

        Assert.Equal("device:new", phone.Key);
        Assert.True(phone.Online);
    }

    [Fact]
    public void Through_another_pc_too_the_phone_in_use_wins()
    {
        var old = new DeviceEntry("old", "S24", DeviceKind.Phone, "SM-S921N", Now.AddDays(-1), false, null);
        var fresh = new DeviceEntry("new", "S24", DeviceKind.Phone, "SM-S921N", Now, true, null);
        var phone = Assert.Single(Others(Overview(new[] { Hub("pc-a", "A", online: true, old, fresh) })), i => !i.IsPc);

        Assert.Equal("via:pc-a:new", phone.Key);
    }

    [Fact]
    public void Battery_watts_show_while_charging_and_a_laptop_lists_its_battery()
    {
        var phone = new DeviceEntry("p1", "S24", DeviceKind.Phone, "SM-S921N", Now, true,
            new DeviceStatus(Battery: 76, Charging: true, BatteryW: 18.4));
        var drawing = new DeviceEntry("p2", "Tab", DeviceKind.Phone, "SM-X710", Now, true,
            new DeviceStatus(Battery: 50, Charging: false, BatteryW: -3.2));
        var laptop = new DeviceEntry("d1", "LAPTOP", DeviceKind.Pc, null, Now, true,
            new DeviceStatus(CpuPct: 9, Battery: 64, Charging: true, Plug: "ac", BatteryW: 45.2), "pc-laptop");
        var items = Others(Overview(Array.Empty<LinkedHubView>(), phone, drawing, laptop));

        Assert.Equal(L.ListBattery(76, true) + " 18.4 W", DeviceList.Summary(items.Single(i => i.Name == "S24")));
        Assert.Equal(L.ListBattery(50, false), DeviceList.Summary(items.Single(i => i.Name == "Tab")));
        var pc = items.Single(i => i.IsPc);
        Assert.Equal("CPU 9.0% · ⚡ 45.2 W", DeviceList.Summary(pc));
        Assert.Equal("CPU 9.0% · " + L.ListBattery(64, false),
            DeviceList.Summary(pc with { Status = pc.Status! with { Charging = false, BatteryW = -12.3 } }));
        Assert.Equal("CPU 9.0%", DeviceList.Summary(pc with { Status = pc.Status! with { BatteryW = 0 } }));
        Assert.Equal(L.PcBattery(64, true, "45.2 W", drawing: false), PcSummaryView.BatteryText(new BatteryReading(64, true, 45.2)));
        Assert.Equal(L.PcBattery(100, true, null, false), PcSummaryView.BatteryText(new BatteryReading(100, true, 0)));
        Assert.Equal(L.PcBattery(71, false, "12.3 W", drawing: true), PcSummaryView.BatteryText(new BatteryReading(71, false, -12.3)));
    }

    [Fact]
    public void A_pc_that_refuses_this_pcs_status_says_so_and_that_its_notifications_wait()
    {
        var hub = Hub("pc-a", "A", online: false) with { Error = "HTTP 400", RelayWaiting = true };

        var pc = Assert.Single(Others(Overview(new[] { hub })));

        Assert.True(pc.RelayWaiting);
        Assert.Equal(L.DevHubRefused("HTTP 400"), DeviceList.Summary(pc));
        Assert.Equal(L.DevHubConnecting, DeviceList.Summary(pc with { Error = LinkErrors.Unreachable, LastSeen = null }));
    }

    [Fact]
    public void Ctrl_v_sends_to_the_selected_phone_or_linked_pc_and_otherwise_asks_where()
    {
        // M-80: the selected device, when it takes sends; this PC or a device seen only through another PC → the picker.
        var all = DeviceList.Build(Overview(new[] { Hub("pc-a", "A", online: true, Phone("p9", "Tab")) }, Phone("p1", "S24")), "HERE");
        string Key(Func<DeviceItem, bool> which) => all.Single(which).Key;

        Assert.Equal(Key(i => i.Role == DeviceRole.Phone), DashboardWindow.PasteKey(all, Key(i => i.Role == DeviceRole.Phone)));
        Assert.Equal(ClipTargetKeys.Pc("pc-a"), DashboardWindow.PasteKey(all, "hub:pc-a"));
        Assert.Null(DashboardWindow.PasteKey(all, DeviceList.SelfKey));
        Assert.Null(DashboardWindow.PasteKey(all, Key(i => i.Role == DeviceRole.ViaHub)));
        Assert.Null(DashboardWindow.PasteKey(all, "device:gone"));
    }

    [Fact]
    public void The_send_message_quotes_text_on_one_line_cut_short_and_never_a_password_managers()
    {
        Assert.Equal("first line second", TrayIconManager.Preview("  first line\r\nsecond \n", 40));
        Assert.Equal("abcde…", TrayIconManager.Preview("abcdefgh", 5));
        Assert.Contains("“abc”", L.ToastTextSent("S24", "abc"));
        Assert.DoesNotContain("“", L.ToastTextSent("S24", null));
    }
}
