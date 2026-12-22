using System.IO;
using LocalOpsBot.Tray.Services;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>The Tray can't read the stored bot token (DECISIONS M-108); it still has to tell that there is one.</summary>
public sealed class TelegramTokenTests
{
    [Fact]
    public void A_stored_token_counts_as_set_up()
    {
        var path = Path.Combine(Wpf.DataDir, "telegram-token-" + Guid.NewGuid().ToString("N"));
        const string own = "ENV:HOMEBASE_TEST_NO_SUCH_VARIABLE";
        Assert.False(ConnectionReadiness.IsTokenConfigured(own, path));
        File.WriteAllText(path, "x");
        Assert.True(ConnectionReadiness.IsTokenConfigured("ENV:HOMEBASE_TELEGRAM_TOKEN", path));
        Assert.True(ConnectionReadiness.IsTokenConfigured(null, path));
        Assert.False(ConnectionReadiness.IsTokenConfigured(own, path)); // the config names a variable of the user's own
        Assert.True(ConnectionReadiness.IsTokenConfigured("123456:written-in-the-config", path + ".none"));
    }

    [Fact]
    public void A_token_just_saved_is_kept_for_a_test_message()
    {
        Assert.Null(TelegramSetup.JustSaved);
        TelegramSetup.Remember("token");
        Assert.Equal("token", TelegramSetup.JustSaved);
        TelegramSetup.Remember(null);
        Assert.Null(TelegramSetup.JustSaved);
    }
}
