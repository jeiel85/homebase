using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>#78: what a linked PC sends is held to the limits this PC applies to its own devices.</summary>
public class PeerLimitsTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-12-10T09:00:00+09:00");

    [Fact]
    public void An_inbox_item_is_cut_to_a_notifications_limits()
    {
        var item = new InboxItem(1, "n1", "dev-1", new string('n', 500), new string('a', 300), new string('t', 5000), new string('b', 50_000), At);

        var bounded = item.Bounded()!;

        Assert.Equal(InboxItem.MaxOriginName, bounded.OriginName.Length);
        Assert.Equal(DeviceNotification.MaxApp, bounded.App.Length);
        Assert.Equal(DeviceNotification.MaxTitle, bounded.Title.Length);
        Assert.Equal(DeviceNotification.MaxBody, bounded.Body!.Length);
        Assert.Equal(("n1", "dev-1", At), (bounded.Id, bounded.OriginId, bounded.Ts));
    }

    [Fact]
    public void An_inbox_item_within_limits_is_unchanged_and_one_without_an_id_or_app_is_dropped()
    {
        var item = new InboxItem(1, "n1", "self", "거실 PC", "KakaoTalk", "엄마", null, At);
        Assert.Equal(item, item.Bounded());
        Assert.Null((item with { Id = "" }).Bounded());
        Assert.Null((item with { Id = new string('x', 65) }).Bounded());
        Assert.Null((item with { App = " " }).Bounded());
    }

    [Fact]
    public void A_linked_pcs_answer_is_bounded()
    {
        // Above a file chunk (4 MiB), well below what would strain the Agent.
        Assert.InRange(HubClient.MaxResponseBytes, TransferProtocol.MaxChunkBodyBytes * 2L, 64L * 1024 * 1024);
    }
}
