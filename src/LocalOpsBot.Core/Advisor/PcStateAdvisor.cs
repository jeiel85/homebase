using System.Text;
using LocalOpsBot.Core.Alerts;
using LocalOpsBot.Core.Localization;
using LocalOpsBot.Core.Monitoring;

namespace LocalOpsBot.Core.Advisor;

/// <summary>
/// Outcome of an advisory request: the LLM's guidance, or a reason it couldn't be produced.
/// <see cref="Code"/> is one of <see cref="AdviceErrors"/> on failure; <see cref="Summary"/> is the
/// state summary the model was given (empty when it never got that far).
/// </summary>
public sealed record AdvisoryResult(bool Ok, string Text, string? Error, string? Code = null, string Summary = "");

public interface IPcStateAdvisor
{
    /// <summary>Collects the current PC state and asks the local LLM for health guidance.</summary>
    /// <param name="unloadModelAfter">Free the model right after the reply (automatic advice, where no
    /// follow-up request is coming).</param>
    Task<AdvisoryResult> AdviseAsync(CancellationToken ct, bool unloadModelAfter = false);

    /// <summary>The compact, human-readable state summary fed to the model (also handy for tests).</summary>
    Task<string> BuildStateSummaryAsync(CancellationToken ct);
}

/// <summary>
/// Turns the machine's current readings (CPU/RAM/disk/network/uptime + recent alerts) into a
/// short summary, prompts the local LLM for plain-language health advice, and returns it.
/// </summary>
public sealed class PcStateAdvisor : IPcStateAdvisor
{
    private const double GiB = 1024.0 * 1024 * 1024;

    private readonly LlmAdvisorOptions _options;
    private readonly ILlmClient _llm;
    private readonly ISystemMetricsCollector _metrics;
    private readonly IDiskCollector _disk;
    private readonly INetworkStatusChecker _network;
    private readonly IAlertStore _alerts;
    private readonly ITemperatureCollector _temperature;
    private readonly AdvisorAlertOptions _limits;

    public PcStateAdvisor(
        LlmAdvisorOptions options,
        ILlmClient llm,
        ISystemMetricsCollector metrics,
        IDiskCollector disk,
        INetworkStatusChecker network,
        IAlertStore alerts,
        ITemperatureCollector temperature,
        AdvisorAlertOptions limits)
    {
        _options = options;
        _llm = llm;
        _metrics = metrics;
        _disk = disk;
        _network = network;
        _alerts = alerts;
        _temperature = temperature;
        _limits = limits;
    }

    public async Task<AdvisoryResult> AdviseAsync(CancellationToken ct, bool unloadModelAfter = false)
    {
        if (!_options.Enabled)
            return new AdvisoryResult(false, "", "The AI advisor is turned off (set llmAdvisor.enabled to true).", AdviceErrors.Disabled);

        var (summary, memoryShort) = await ReadStateAsync(ct);
        // Asked for by hand, advice is given even when memory is short, but the model leaves right after and the
        // reply says what it cost (#180). The note travels with the text, so every place that shows advice has it.
        var result = await _llm.GenerateAsync(BuildPrompt(summary), ct, unloadModelAfter || memoryShort);
        return result.Ok
            ? new AdvisoryResult(true, memoryShort ? result.Text + "\n\n" + Strings.AdviceLoadedOnLowMemory : result.Text, null, null, summary)
            : new AdvisoryResult(false, "", result.Error, result.Code ?? AdviceErrors.Failed, summary);
    }

    public async Task<string> BuildStateSummaryAsync(CancellationToken ct) => (await ReadStateAsync(ct)).Summary;

    private async Task<(string Summary, bool MemoryShort)> ReadStateAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();

        var m = await _metrics.CollectAsync(ct);
        if (m.Success && m.Snapshot is { } s)
        {
            sb.AppendLine($"Host: {s.HostName}{(string.IsNullOrEmpty(s.OsVersion) ? "" : $" ({s.OsVersion})")}");
            var u = s.Uptime;
            sb.AppendLine($"Uptime: {(u.Days > 0 ? $"{u.Days}d " : "")}{u.Hours}h {u.Minutes}m");
            if (s.CpuUsagePercent is double cpu)
                sb.AppendLine($"CPU load: {cpu:F0}%");
            if (s.TotalMemoryBytes is long total && s.AvailableMemoryBytes is long avail && total > 0)
            {
                var usedGb = (total - avail) / GiB;
                var totalGb = total / GiB;
                var pct = s.MemoryUsagePercent ?? (usedGb / totalGb * 100);
                sb.AppendLine($"RAM: {usedGb:F1}/{totalGb:F1} GB ({pct:F0}%)");
            }
            if (s.CommitUsagePercent is double commit)
                sb.AppendLine($"Committed memory: {commit:F0}% of RAM + page file");
        }

        var net = await _network.CollectAsync(ct);
        if (net.Success && net.Snapshot is { } n)
            sb.AppendLine($"Network: {(n.IsOnline ? "online" : "OFFLINE")}{(n.PingLatencyMs is long p ? $", ping {p}ms" : "")}");

        var disk = await _disk.CollectAsync(ct);
        if (disk.Success && disk.Snapshot is { } disks)
        {
            foreach (var d in disks)
            {
                if (!d.IsReady) continue;
                sb.AppendLine($"Disk {d.Name}: {d.FreeBytes / GiB:F0} GB free / {d.TotalBytes / GiB:F0} GB ({d.UsedPercent:F0}% used)");
            }
        }

        var temp = await _temperature.CollectAsync(ct);
        if (temp.Success && temp.Snapshot is { Sensors.Count: > 0 } t)
        {
            // Report the hottest sensor per category — that's what flags an abnormal reading.
            foreach (var (kind, label) in new[] { ("Cpu", "CPU"), ("Gpu", "GPU"), ("Board", "Board") })
            {
                var group = t.Sensors.Where(x => x.Kind == kind).ToList();
                if (group.Count == 0) continue;
                sb.AppendLine($"{label} temp: {group.Max(x => x.Celsius):F0}°C");
            }
        }

        try
        {
            var alerts = await _alerts.GetRecentAsync(20, ct);
            var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
            var recent = alerts.Where(a => a.CreatedAt >= cutoff).ToList();
            sb.AppendLine($"Alerts (last 24h): {recent.Count}");
            foreach (var a in recent.Take(3))
                sb.AppendLine($"  - [{a.Severity}] {a.Title}");
        }
        catch
        {
            // Alert history is best-effort context; omit it if the store is unavailable.
        }

        return (sb.ToString().TrimEnd(), HealthThresholdEvaluator.IsMemoryShort(m.Snapshot, _limits));
    }

    private string BuildPrompt(string summary) =>
        "You are a concise Windows PC health advisor. Based ONLY on the current readings below, " +
        "point out anything abnormal or worth checking and suggest concrete next steps. " +
        "Use a few short bullet points. If everything looks healthy, say so in one line. " +
        "Do not invent readings that are not given. " +
        $"Write the reply in {AdvisorLanguage.Resolve(_options.Language)}.\n\n" +
        "Current readings:\n" + summary;
}
