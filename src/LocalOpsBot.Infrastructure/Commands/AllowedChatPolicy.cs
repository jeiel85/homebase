using LocalOpsBot.Core.Commands;
using LocalOpsBot.Infrastructure.Telegram;
using Microsoft.Extensions.Options;

namespace LocalOpsBot.Infrastructure.Commands;

public sealed class AllowedChatPolicy : IChatAuthorizationPolicy
{
    private readonly HashSet<long> _allowedChatIds;
    private readonly HashSet<long> _allowedUserIds;

    public AllowedChatPolicy(IOptions<TelegramOptions> options)
    {
        _allowedChatIds = new HashSet<long>(options.Value.AllowedChatIds);
        _allowedUserIds = new HashSet<long>(options.Value.AllowedUserIds);
    }

    public bool IsAllowed(long chatId, long? userId)
        => _allowedChatIds.Contains(chatId)
           && (_allowedUserIds.Count == 0 || (userId is { } user && _allowedUserIds.Contains(user)));
}
