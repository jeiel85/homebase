using LocalOpsBot.Tray.Services.Mobile;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>What a password manager's copy looks like on the Windows clipboard (DECISIONS M-62).</summary>
public class ClipboardShareTests
{
    private static Func<string, int?> Values(params (string Format, int Value)[] values) =>
        f => values.Where(v => v.Format == f).Select(v => (int?)v.Value).FirstOrDefault();

    [Fact]
    public void Plain_text_is_not_sensitive()
    {
        Assert.False(ClipboardShare.IsSensitive(new[] { "UnicodeText", "Text", "OEMText", "Locale" }, Values()));
    }

    [Theory]
    [InlineData(ClipboardShare.ExcludeMonitor)]
    [InlineData(ClipboardShare.ViewerIgnore)]
    public void A_privacy_marker_format_makes_it_sensitive(string format)
    {
        Assert.True(ClipboardShare.IsSensitive(new[] { "UnicodeText", format }, Values()));
    }

    [Theory]
    [InlineData(ClipboardShare.CanIncludeInHistory)]
    [InlineData(ClipboardShare.CanUploadToCloud)]
    public void Keeping_it_out_of_history_or_the_cloud_makes_it_sensitive(string format)
    {
        Assert.True(ClipboardShare.IsSensitive(new[] { "UnicodeText", format }, Values((format, 0))));
        // Allowed explicitly (value 1), or a value that can't be read: not a password manager's mark.
        Assert.False(ClipboardShare.IsSensitive(new[] { "UnicodeText", format }, Values((format, 1))));
        Assert.False(ClipboardShare.IsSensitive(new[] { "UnicodeText", format }, Values()));
    }

    [Fact]
    public async Task A_frozen_bitmap_taken_on_the_UI_thread_encodes_as_PNG_on_a_worker_thread()
    {
        // #139: a copied picture is read on the UI thread but encoded elsewhere, so a big capture doesn't stall the window.
        System.Windows.Media.Imaging.BitmapSource? image = null;
        await Wpf.Run(() =>
        {
            var pixels = new byte[4 * 8 * 8];
            Array.Fill(pixels, (byte)0x80);
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(8, 8, 96, 96,
                System.Windows.Media.PixelFormats.Bgra32, null, pixels, 4 * 8);
            bitmap.Freeze();
            image = bitmap;
            return Task.CompletedTask;
        });
        var png = await Task.Run(() => ClipboardShare.Encode(image!));
        Assert.NotNull(png);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png![..4]);
    }
}
