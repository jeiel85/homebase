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
    Task<LlmResult> GenerateAsync(string prompt, CancellationToken ct);
}
