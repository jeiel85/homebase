using System.Windows.Controls;
using LocalOpsBot.Tray.Services.Mobile;
using Xunit;
using Route = LocalOpsBot.Tray.DashboardWindow.ToastRoute;

namespace LocalOpsBot.Tray.Tests;

/// <summary>Where the Homebase window's send message goes, and what Ctrl+V leaves alone (#139).</summary>
public class DashboardSendMessageTests
{
    [Fact]
    public void Off_the_Devices_page_an_outcome_comes_as_a_balloon_and_progress_is_dropped()
    {
        Assert.Equal(Route.Balloon, DashboardWindow.Route(1, 1, null, SendNoticeKind.Sent, devicesInView: false));
        Assert.Equal(Route.Balloon, DashboardWindow.Route(1, 1, null, SendNoticeKind.Failed, devicesInView: false));
        Assert.Equal(Route.Ignore, DashboardWindow.Route(1, 1, null, SendNoticeKind.Working, devicesInView: false));
        Assert.Equal(Route.Window, DashboardWindow.Route(1, 1, null, SendNoticeKind.Sent, devicesInView: true));
    }

    [Fact]
    public void An_older_send_never_covers_a_newer_sends_message()
    {
        // Send 2 is up ("sending…"): send 1 finishing late goes to a balloon, its late progress nowhere.
        Assert.Equal(Route.Balloon, DashboardWindow.Route(1, 2, 2, SendNoticeKind.Sent, devicesInView: true));
        Assert.Equal(Route.Balloon, DashboardWindow.Route(1, 2, 2, SendNoticeKind.Failed, devicesInView: true));
        Assert.Equal(Route.Ignore, DashboardWindow.Route(1, 2, 2, SendNoticeKind.Working, devicesInView: true));
        // Send 2's own outcome replaces its "sending…".
        Assert.Equal(Route.Window, DashboardWindow.Route(2, 2, 2, SendNoticeKind.Sent, devicesInView: true));
        // Nothing up any more (send 2's message went): send 1's outcome may show.
        Assert.Equal(Route.Window, DashboardWindow.Route(1, 2, null, SendNoticeKind.Sent, devicesInView: true));
    }

    [Fact]
    public async Task Ctrl_V_is_left_to_any_control_that_takes_text()
    {
        await Wpf.Run(() =>
        {
            Assert.True(DashboardWindow.TakesPaste(new TextBox()));
            Assert.True(DashboardWindow.TakesPaste(new PasswordBox()));
            Assert.True(DashboardWindow.TakesPaste(new ComboBox { IsEditable = true }));
            Assert.False(DashboardWindow.TakesPaste(new ComboBox()));
            Assert.False(DashboardWindow.TakesPaste(new Button()));
            Assert.False(DashboardWindow.TakesPaste(null));
            // Something inside a text input counts as the input; a panel that merely holds one doesn't.
            var panel = new StackPanel();
            panel.Children.Add(new TextBox());
            Assert.False(DashboardWindow.TakesPaste(panel));
            var inner = new Border();
            var editable = new ComboBox { IsEditable = true };
            editable.Items.Add(new ContentControl { Content = inner });
            Assert.True(DashboardWindow.TakesPaste(inner));
            return Task.CompletedTask;
        });
    }
}
