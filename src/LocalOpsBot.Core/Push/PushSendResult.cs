using LocalOpsBot.Core.Delivery;

namespace LocalOpsBot.Core.Push;

/// <summary>
/// The result of one direct push to one phone (clipboard, files, folders, commands; DECISIONS M-62, M-96).
/// <c>Kind</c> says why it failed as a value, so callers classify it (a rate limit is <c>push_limited</c>)
/// without reading <c>Error</c>, which is detail for the log only.
/// </summary>
public readonly record struct PushSendResult(bool Ok, OutboundFailureKind Kind = OutboundFailureKind.None, string? Error = null)
{
    public static PushSendResult Sent => new(true);

    public static PushSendResult Failed(OutboundFailureKind kind, string? error) => new(false, kind, error);

    public void Deconstruct(out bool ok, out string? error)
    {
        ok = Ok;
        error = Error;
    }
}
