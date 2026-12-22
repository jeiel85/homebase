namespace LocalOpsBot.Core.Advisor;

/// <summary>Outcome of a single LLM completion. Failures are returned, not thrown, so callers
/// can show a friendly message (server down, model not pulled, timeout) instead of crashing.
/// <see cref="Code"/> says which failure it was (one of <see cref="AdviceErrors"/>), for callers that
/// show their own wording — the phone app and the tray.
/// <see cref="Truncated"/>: the reply stopped at the output budget, not where the model ended it (#131).</summary>
public sealed record LlmResult(bool Ok, string Text, string? Error, string? Code = null, bool Truncated = false);

/// <summary>A minimal local-LLM text-completion client (implemented against Ollama's HTTP API).</summary>
public interface ILlmClient
{
    /// <param name="unloadAfter">Free the model as soon as the reply is done, instead of keeping it
    /// loaded for <see cref="LlmAdvisorOptions.KeepAliveMinutes"/>.</param>
    Task<LlmResult> GenerateAsync(string prompt, CancellationToken ct, bool unloadAfter = false);

    /// <summary>Frees the model now if it is loaded. Best effort: a server that is down has nothing to free.</summary>
    Task UnloadAsync(CancellationToken ct);
}
