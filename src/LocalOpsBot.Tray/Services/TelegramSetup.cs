using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LocalOpsBot.Core.Telegram;

namespace LocalOpsBot.Tray.Services;

internal enum TelegramApplyOutcome { Saved, InvalidToken, InvalidChatId, UpdaterMissing, Failed, Cancelled }

internal sealed record TelegramApplyResult(TelegramApplyOutcome Outcome, int ExitCode = 0, string? Error = null);

/// <summary>
/// Saves the bot token and chat ID with one administrator prompt: Homebase.Updater.exe stores the token where only
/// administrators can read it, writes the config with the chat allowlist and restarts the service. The token reaches it
/// through a pipe (<see cref="SecretPipe"/>), never on the command line.
/// </summary>
internal static class TelegramSetup
{
    public static bool IsValidToken(string token) => TelegramTokenStore.IsValid(token);
    public static bool IsValidChatId(string chatId) => Regex.IsMatch(chatId, @"\A-?[0-9]{4,}\z") && long.TryParse(chatId, out _);

    private static readonly TimeSpan TestWindow = TimeSpan.FromMinutes(10);
    private static (string Token, long At)? _saved;

    /// <summary>
    /// The token saved here in the last 10 minutes, for a test message right after setting it up; null otherwise. The Tray
    /// can't read the stored one (M-108).
    /// </summary>
    public static string? JustSaved
    {
        get
        {
            if (_saved is not { } s) return null;
            if (Environment.TickCount64 - s.At < TestWindow.TotalMilliseconds) return s.Token;
            _saved = null;
            return null;
        }
    }

    internal static void Remember(string? token) => _saved = token is null ? null : (token, Environment.TickCount64);

    public static async Task<TelegramApplyResult> ApplyAsync(string token, string chatId)
    {
        if (!IsValidToken(token)) return new(TelegramApplyOutcome.InvalidToken);
        if (!IsValidChatId(chatId)) return new(TelegramApplyOutcome.InvalidChatId);

        try
        {
            var root = await ElevatedConfig.ReadAsync();
            Change(root, long.Parse(chatId));
            switch (await ElevatedConfig.ApplyAsync(root, token))
            {
                case null: return new(TelegramApplyOutcome.Cancelled);
                case 0:
                    Remember(token);
                    return new(TelegramApplyOutcome.Saved);
                case var code: return new(TelegramApplyOutcome.Failed, code.Value);
            }
        }
        catch (FileNotFoundException)
        {
            return new(TelegramApplyOutcome.UpdaterMissing);
        }
        catch (Exception ex)
        {
            return new(TelegramApplyOutcome.Failed, Error: ex.Message);
        }
    }

    /// <summary>The config names the token's store by the old variable; only this chat may use the bot.</summary>
    internal static void Change(JsonObject root, long chatId)
    {
        ElevatedConfig.SetValue(root, "telegram", "botToken", "ENV:" + TelegramTokenStore.Variable);
        ElevatedConfig.SetValue(root, "telegram", "allowedChatIds", new JsonArray(chatId));
    }
}
