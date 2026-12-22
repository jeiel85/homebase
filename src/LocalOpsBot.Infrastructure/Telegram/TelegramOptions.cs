namespace LocalOpsBot.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public string BotToken { get; init; } = string.Empty;
    public IReadOnlyList<long> AllowedChatIds { get; init; } = Array.Empty<long>();

    /// <summary>
    /// User IDs that may give commands; empty = anyone in an allowed chat. Matters for a group chat, where people who
    /// join later could otherwise use the bot (#78).
    /// </summary>
    public IReadOnlyList<long> AllowedUserIds { get; init; } = Array.Empty<long>();
    public int PollingTimeoutSeconds { get; init; } = 30;
    public int PollingErrorBackoffSeconds { get; init; } = 10;
    public string ParseMode { get; init; } = "HTML";
    public bool DisableWebPagePreview { get; init; } = true;
    public bool RespondToUnauthorized { get; init; } = false;
}
