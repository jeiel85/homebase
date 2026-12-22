using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using LocalOpsBot.Core.Updates;
using LocalOpsBot.Tray.Services;
using LocalOpsBot.UpdateSigning;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// The update flow's windows when the download fails (issue #71, regression of v0.39.1): the result
/// notice replaces the progress window instead of opening behind it, and an unattended install
/// shows no notice at all.
/// </summary>
public sealed class UpdateFlowWindowTests
{
    private static readonly UpdateInfo Release = new(
        new Version(9, 9, 9), "https://updates.invalid/Homebase.zip", null, "", DateTimeOffset.UtcNow);

    /// <summary>Open windows when the notice appeared.</summary>
    private sealed record AtNotice(bool ProgressOpen, bool NoticeEnabled, int OtherVisible);

    [Fact]
    public Task Failed_download_closes_the_progress_window_before_the_notice() => Wpf.Run(async () =>
    {
        AtNotice? seen = null;
        var poll = Watch(dialog =>
        {
            var visible = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w != dialog).ToList();
            seen = new AtNotice(visible.OfType<UpdateProgressWindow>().Any(), dialog.IsEnabled, visible.Count);
            dialog.Close();
        });

        var outcome = await Coordinator().DownloadAndApplyAsync(Release, null, unattended: false);
        poll.Stop();

        Assert.Equal(UpdateOutcome.Failed, outcome);
        Assert.NotNull(seen);
        // v0.39.1's bug: the progress window was still open (and disabled by the modal notice under it).
        Assert.False(seen.ProgressOpen);
        Assert.True(seen.NoticeEnabled);
        Assert.Equal(0, seen.OtherVisible);
        Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(), w => w.IsVisible);
    });

    [Fact]
    public Task Unattended_failure_shows_no_notice_and_records_the_outcome() => Wpf.Run(async () =>
    {
        File.Delete(UpdateAutoOutcome.FilePath);
        var noticeShown = false;
        var poll = Watch(dialog =>
        {
            noticeShown = true;
            dialog.Close(); // so a regression fails the test instead of hanging it
        });

        var outcome = await Coordinator().DownloadAndApplyAsync(Release, null, unattended: true);
        poll.Stop();

        Assert.Equal(UpdateOutcome.Failed, outcome);
        Assert.False(noticeShown);
        Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(), w => w.IsVisible);
        Assert.Equal(AutoInstallResult.Failed, UpdateAutoOutcome.Read()?.Result);
    });

    /// <summary>The tray's path for a release that isn't signed, or not by us (DECISIONS M-110): refused before the package is fetched.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("https://updates.invalid/Homebase-Setup.zip.sig")]
    public Task Unsigned_or_wrongly_signed_release_is_not_installed(string? signatureUrl) => Wpf.Run(async () =>
    {
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var http = new Always(UpdateSignature.Sign(new SignedUpdate(Release.Version, 1, new string('a', 64)), attacker));
        var poll = Watch(dialog => dialog.Close());

        var outcome = await new UpdateCoordinator(new UpdateService(new HttpClient(http)))
            .DownloadAndApplyAsync(Release with { SignatureUrl = signatureUrl }, null, unattended: false);
        poll.Stop();

        Assert.Equal(UpdateOutcome.Failed, outcome);
        Assert.DoesNotContain(Release.DownloadUrl, http.Requested);
    });

    private sealed class Always(string content) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(content) });
        }
    }

    private static UpdateCoordinator Coordinator() =>
        new(new UpdateService(new HttpClient(new NotFound())));

    /// <summary>Calls <paramref name="onNotice"/> once, on the UI thread, when a notice is up.</summary>
    private static DispatcherTimer Watch(Action<MessageDialog> onNotice)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<MessageDialog>().FirstOrDefault(w => w.IsVisible) is not { } dialog) return;
            timer.Stop();
            onNotice(dialog);
        };
        timer.Start();
        return timer;
    }

    private sealed class NotFound : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}
