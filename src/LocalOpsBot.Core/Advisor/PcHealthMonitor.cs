using System.Globalization;
using LocalOpsBot.Core.Alerts;
using LocalOpsBot.Core.Localization;
using LocalOpsBot.Core.Monitoring;

namespace LocalOpsBot.Core.Advisor;

/// <summary>What a single monitor poll decided (also handy for logging and tests).</summary>
public enum AdviseOutcome
{
    Disabled,
    NoBreach,
    BelowStreak,
    InCooldown,
    AdviceFailed,
    Advised,

    /// <summary>Memory was short, so the alert went out without asking the LLM.</summary>
    AlertedWithoutAdvice
}

/// <summary>Outcome of one poll, with the breaches seen and an optional human-readable detail.</summary>
public sealed record PollResult(AdviseOutcome Outcome, IReadOnlyList<HealthBreach> Breaches, string? Detail);

/// <summary>
/// Active health advisor: one poll samples the machine, evaluates thresholds, and — when a breach
/// persists (sustained streak) and the cooldown has elapsed — asks the LLM for advice and
/// dispatches it as an alert. When memory is one of the breaches the alert goes out without the LLM,
/// because loading a model would take several more GB at the worst moment. All spam control lives
/// here so the LLM is not called needlessly; the alert dispatcher's mute/dedup/rate-limit stay a
/// final backstop. Held as a singleton because the breach streak is in-memory state across polls.
/// </summary>
public sealed class PcHealthMonitor
{
    private const string LastAdvisedKey = "advisor.last_advised_at";

    // Keep the advice comfortably under Telegram's 4096-char message limit, leaving room for the
    // trigger line, the alert title, and HTML escaping (which can expand some characters).
    private const int MaxAdviceChars = 3500;

    private readonly ISystemMetricsCollector _metrics;
    private readonly IDiskCollector _disk;
    private readonly ITemperatureCollector _temperature;
    private readonly IPcStateAdvisor _advisor;
    private readonly IAlertDispatcher _dispatcher;
    private readonly IStateStore _state;
    private readonly AdvisorAlertOptions _options;
    private readonly string _machineName = Environment.MachineName;

    private int _breachStreak;

    public PcHealthMonitor(
        ISystemMetricsCollector metrics,
        IDiskCollector disk,
        ITemperatureCollector temperature,
        IPcStateAdvisor advisor,
        IAlertDispatcher dispatcher,
        IStateStore state,
        AdvisorAlertOptions options)
    {
        _metrics = metrics;
        _disk = disk;
        _temperature = temperature;
        _advisor = advisor;
        _dispatcher = dispatcher;
        _state = state;
        _options = options;
    }

    public async Task<PollResult> PollOnceAsync(CancellationToken ct)
    {
        if (!_options.Enabled)
            return new PollResult(AdviseOutcome.Disabled, [], null);

        var metrics = (await _metrics.CollectAsync(ct)).Snapshot;
        var disks = (await _disk.CollectAsync(ct)).Snapshot;
        var temps = (await _temperature.CollectAsync(ct)).Snapshot;

        var breaches = HealthThresholdEvaluator.Evaluate(metrics, disks, temps, _options);
        if (breaches.Count == 0)
        {
            _breachStreak = 0;
            return new PollResult(AdviseOutcome.NoBreach, breaches, null);
        }

        var needed = Math.Max(1, _options.ConsecutiveBreaches);
        _breachStreak = Math.Min(_breachStreak + 1, needed);
        if (_breachStreak < needed)
            return new PollResult(AdviseOutcome.BelowStreak, breaches, $"streak {_breachStreak}/{needed}");

        if (await InCooldownAsync(ct))
            return new PollResult(AdviseOutcome.InCooldown, breaches, null);

        var memoryShort = breaches.Any(b => b.Kind == HealthBreach.Memory);
        string advice;
        if (memoryShort)
        {
            advice = Strings.AdviceSkippedLowMemory;
        }
        else
        {
            var result = await _advisor.AdviseAsync(ct, unloadModelAfter: true);
            if (!result.Ok)
                return new PollResult(AdviseOutcome.AdviceFailed, breaches, result.Error);
            advice = Truncate(result.Text, MaxAdviceChars);
        }

        var trigger = string.Join("; ", breaches.Select(b => b.Detail));
        var body = $"{Strings.TriggeredBy(trigger)}\n\n{advice}";
        await _dispatcher.DispatchAsync(new AlertEvent(
            Guid.NewGuid().ToString("N"), "advisor", AlertSeverity.Warning,
            Strings.PcHealthAdvice, body, "advisor:health", _machineName, DateTimeOffset.UtcNow), ct);

        // Record the cooldown only after a successful dispatch, so a send failure lets it retry.
        await _state.SetAsync(LastAdvisedKey, DateTimeOffset.UtcNow.ToString("O"), ct);
        return new PollResult(
            memoryShort ? AdviseOutcome.AlertedWithoutAdvice : AdviseOutcome.Advised, breaches, trigger);
    }

    private async Task<bool> InCooldownAsync(CancellationToken ct)
    {
        var raw = await _state.GetAsync(LastAdvisedKey, ct);
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last))
            return DateTimeOffset.UtcNow - last < TimeSpan.FromMinutes(_options.CooldownMinutes);
        return false;
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max].TrimEnd() + "…";
}
