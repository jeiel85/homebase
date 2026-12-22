using LocalOpsBot.Core.Monitoring;

namespace LocalOpsBot.Core.Advisor;

/// <summary>
/// The LLM's note about an event, or why there is none, for the log. <see cref="AskedLlm"/>: a request went to the
/// LLM, so the model may be loaded now (also when the reply failed or timed out).
/// </summary>
public sealed record EventInterpretation(string? Note, string? SkipReason, bool AskedLlm)
{
    public const string MemoryShort = "memory is short";
}

public interface IEventLogAdvisor
{
    /// <summary>
    /// Asks the local LLM to explain an event in a couple of sentences plus one concrete action, in
    /// the bot language. The note is <c>null</c> when interpretation is unavailable (LLM off/unreachable, or
    /// memory too short to load a model) so the caller can still send the alert without it.
    /// </summary>
    Task<EventInterpretation> InterpretAsync(WindowsEventLogItem e, CancellationToken ct);

    /// <summary>Frees the model after the last interpretation of a poll, rather than after <c>keepAliveMinutes</c>.</summary>
    Task ReleaseModelAsync(CancellationToken ct);
}

/// <summary>
/// Runs a raised Windows event through the local LLM to add a plain-language "what this means +
/// what to check" note to the alert. Gated by <see cref="EventLogOptions.LlmInterpret"/> at the
/// call site; failures are swallowed (no note, only a reason) so a down LLM never blocks the alert.
/// </summary>
public sealed class EventLogAdvisor : IEventLogAdvisor
{
    private readonly LlmAdvisorOptions _options;
    private readonly ILlmClient _llm;
    private readonly ISystemMetricsCollector _metrics;
    private readonly AdvisorAlertOptions _limits;

    public EventLogAdvisor(
        LlmAdvisorOptions options, ILlmClient llm, ISystemMetricsCollector metrics, AdvisorAlertOptions limits)
    {
        _options = options;
        _llm = llm;
        _metrics = metrics;
        _limits = limits;
    }

    public async Task<EventInterpretation> InterpretAsync(WindowsEventLogItem e, CancellationToken ct)
    {
        var asked = false;
        try
        {
            // Loading a model takes several GB, so leave the LLM alone while memory is short (M-100).
            var metrics = (await _metrics.CollectAsync(ct)).Snapshot;
            if (HealthThresholdEvaluator.IsMemoryShort(metrics, _limits))
                return new EventInterpretation(null, EventInterpretation.MemoryShort, AskedLlm: false);

            asked = true;
            var result = await _llm.GenerateAsync(BuildPrompt(e), ct);
            return result.Ok && !string.IsNullOrWhiteSpace(result.Text)
                ? new EventInterpretation(result.Text.Trim(), null, AskedLlm: true)
                : new EventInterpretation(null, $"LLM {result.Code ?? AdviceErrors.Failed}: {result.Error}", AskedLlm: true);
        }
        catch (Exception ex)
        {
            // Interpretation is best-effort context — never let it break the alert.
            return new EventInterpretation(null, ex.Message, asked);
        }
    }

    public async Task ReleaseModelAsync(CancellationToken ct)
    {
        try { await _llm.UnloadAsync(ct); }
        catch { /* the model then goes after keepAliveMinutes, as before */ }
    }

    // Cap the message fed to the model so a pathologically long event can't bloat the prompt.
    private const int MaxMessageChars = 1000;

    private string BuildPrompt(WindowsEventLogItem e) =>
        "You are a concise Windows troubleshooter. A Windows Event Log entry was raised. In 1-3 short " +
        "sentences, explain what it most likely means and one concrete thing to check or do. If it is " +
        "usually harmless, say so. Do not invent details beyond what is given. " +
        $"Write the reply in {AdvisorLanguage.Resolve(_options.Language)}.\n\n" +
        $"Level: {e.Level}\n" +
        $"Source: {e.ProviderName ?? e.LogName}\n" +
        $"Event ID: {e.EventId}\n" +
        $"Log: {e.LogName}\n" +
        $"Message: {Truncate(e.Message, MaxMessageChars)}";

    private static string Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= max ? value : value.Substring(0, max) + "…";
    }
}
