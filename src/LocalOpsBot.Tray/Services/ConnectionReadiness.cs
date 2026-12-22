using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.ServiceProcess;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Core.Telegram;
using LocalOpsBot.Infrastructure.Llm;
using LocalOpsBot.Infrastructure.Telegram;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace LocalOpsBot.Tray.Services;

internal enum AgentServiceState { NotInstalled, Stopped, Running }

internal sealed record ReadinessSnapshot(
    AgentServiceState Service,
    bool TokenConfigured,
    bool ChatConfigured,
    long? PrimaryChatId);

internal sealed record TestSendResult(bool Ok, string Message);

internal sealed record OllamaProbe(
    OllamaReadiness Status, string Model, string Endpoint, string? Detail,
    IReadOnlyList<string>? InstalledModels = null)
{
    /// <summary>The models the server reported as pulled (none when it couldn't be reached).</summary>
    public IReadOnlyList<string> Installed => InstalledModels ?? [];
}

/// <summary>Where the phone connection (the main alert channel) stands, for the setup checklist.</summary>
internal enum PhoneReadiness
{
    /// <summary><c>mobile:enabled</c> is off: Settings › Phone turns it on.</summary>
    Off,
    /// <summary>On, but the Tray has no bridge to the Agent (service stopped or still starting).</summary>
    NoBridge,
    /// <summary>On and reachable, but no phone is paired yet.</summary>
    NoPhone,
    /// <summary>At least one phone is paired.</summary>
    Ready,
    /// <summary>The Agent did not answer the device list.</summary>
    Unknown,
}

internal sealed record PhoneProbe(PhoneReadiness Status, int Phones);

/// <summary>
/// Read-only view of whether this machine can reach its owner — the phone connection (the main
/// channel) and Telegram (the optional fallback) — plus a one-shot test send. Everything here works
/// without elevation: the Agent service status comes from <see cref="ServiceController"/>, the paired
/// phones from the Agent over the Tray's mobile bridge, the chat allowlist from the world-readable
/// ProgramData config the installer writes. Of the bot token it can only see that there is one
/// (<see cref="TelegramTokenStore"/>). Nothing is written back — onboarding only guides and probes.
/// </summary>
internal sealed class ConnectionReadiness
{
    private const string ServiceName = "Homebase.Agent";

    public ReadinessSnapshot Probe()
    {
        var config = LoadConfig();
        var chatId = ReadPrimaryChatId(config);
        return new ReadinessSnapshot(
            Service: ReadServiceState(),
            TokenConfigured: IsTokenConfigured(config["telegram:botToken"], TelegramTokenStore.DefaultPath),
            ChatConfigured: chatId is not null,
            PrimaryChatId: chatId);
    }

    /// <summary>
    /// Checks the phone connection: whether it is turned on, whether the Tray's bridge to the Agent is
    /// up, and how many phones the Agent has paired. Uses the bridge the tray already runs; it never
    /// starts one. Throws what <see cref="Mobile.MobileBridgeClient.RequestAsync"/> throws when the
    /// bridge drops mid-request.
    /// </summary>
    public async Task<PhoneProbe> ProbePhoneAsync(CancellationToken ct)
    {
        var enabled = Mobile.MobileHost.IsEnabled();
        if (!enabled || Mobile.MobileHost.Client is not { IsConnected: true } bridge)
            return ClassifyPhone(enabled, bridgeConnected: false, devices: null);

        var response = await bridge.RequestAsync(MobileBridge.OpDevicesList, ct: ct);
        var devices = (bool?)response["ok"] == true
            ? response["payload"]?.Deserialize<List<MobileDeviceInfo>>(MobileProtocol.Json) ?? new()
            : null; // an error reply (an Agent that doesn't know the op): don't claim no phone is paired
        return ClassifyPhone(enabled, bridgeConnected: true, devices);
    }

    /// <summary>
    /// The phone row's state from what the Tray knows. <paramref name="devices"/> is the Agent's device
    /// list, null when it could not be read; linked PCs in it (device groups) are not phones.
    /// </summary>
    internal static PhoneProbe ClassifyPhone(bool enabled, bool bridgeConnected, IReadOnlyCollection<MobileDeviceInfo>? devices)
    {
        if (!enabled) return new PhoneProbe(PhoneReadiness.Off, 0);
        if (!bridgeConnected) return new PhoneProbe(PhoneReadiness.NoBridge, 0);
        if (devices is null) return new PhoneProbe(PhoneReadiness.Unknown, 0);
        var phones = devices.Count(d => DeviceKind.Normalize(d.Kind) == DeviceKind.Phone);
        return new PhoneProbe(phones > 0 ? PhoneReadiness.Ready : PhoneReadiness.NoPhone, phones);
    }

    /// <summary>
    /// Sends a test notification. When the Agent is reachable over the mobile bridge, it goes through
    /// the Agent's router like a real alert — phone push first, Telegram as the fallback (DECISIONS M-19).
    /// Otherwise (Agent not running yet during setup, or the mobile feature off) it falls back to a
    /// direct Telegram send so the setup wizard can still verify the bot.
    /// </summary>
    public async Task<TestSendResult> SendTestMessageAsync(CancellationToken ct)
    {
        if (Mobile.MobileHost.Client is { IsConnected: true } bridge)
        {
            try
            {
                var response = await bridge.RequestAsync(LocalOpsBot.Core.Mobile.MobileBridge.OpNotifyTest, ct: ct);
                var result = response["payload"]?.Deserialize<LocalOpsBot.Core.Mobile.NotifyTestResult>(
                    LocalOpsBot.Core.Mobile.MobileProtocol.Json);
                if (result is { Delivered: true })
                    return new TestSendResult(true, L.TestSentVia(result.Channel ?? "?"));
                if (result is not null)
                    return new TestSendResult(false, L.TestFailed(result.Error ?? "?"));
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Text.Json.JsonException)
            {
                // Bridge dropped mid-request: fall through to the direct Telegram check.
            }
        }

        return await SendTelegramTestAsync(ct);
    }

    private async Task<TestSendResult> SendTelegramTestAsync(CancellationToken ct)
    {
        var config = LoadConfig();
        var stored = IsTokenConfigured(config["telegram:botToken"], TelegramTokenStore.DefaultPath);
        var token  = TelegramSetup.JustSaved ?? ResolveToken(config["telegram:botToken"]);
        var chatId = ReadPrimaryChatId(config);

        if (string.IsNullOrWhiteSpace(token))
            return new TestSendResult(false, stored ? L.TestTokenStored : L.TestNoToken);
        if (chatId is null)
            return new TestSendResult(false, L.TestNoChat);

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            // Pass the already-resolved token as a literal so the send uses the freshly-read
            // machine value regardless of whether this process inherited the env var at start.
            var options = Options.Create(new TelegramOptions { BotToken = token });
            var client  = new TelegramClient(http, options);
            await client.SendMessageAsync(
                chatId.Value,
                L.TestMessageBody,
                new TelegramSendOptions(ParseMode: null), // plain text: no HTML entity pitfalls
                ct);
            return new TestSendResult(true, L.TestSent(chatId.Value));
        }
        catch (Exception ex)
        {
            // Defensive: the bot token is embedded in the Telegram request URL, so scrub it
            // from any exception text before it reaches the UI.
            return new TestSendResult(false, L.TestFailed(Redact(ex.Message, token)));
        }
    }

    /// <summary>
    /// Checks whether the local Ollama server (from the same config the Agent reads) is running
    /// and has the configured model pulled, so onboarding can guide the user through AI setup.
    /// </summary>
    public async Task<OllamaProbe> ProbeOllamaAsync(CancellationToken ct)
    {
        var config = LoadConfig();
        var endpoint = config["llmAdvisor:endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint)) endpoint = "http://127.0.0.1:11434";
        var model = config["llmAdvisor:model"];
        if (string.IsNullOrWhiteSpace(model)) model = "llama3.2:1b";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var result = await new OllamaReadinessChecker(http).CheckAsync(endpoint, model, ct);
        return new OllamaProbe(result.Status, model, endpoint, result.Detail, result.InstalledModels);
    }

    private static string Redact(string message, string token) =>
        string.IsNullOrEmpty(token) ? message : message.Replace(token, "***");

    // Same config sources the Agent reads (ProgramData JSON + HOMEBASE__ env), via the shared
    // loader. Rebuilt per call so it reflects the current file state.
    private static IConfigurationRoot LoadConfig() => TrayConfig.Load();

    // Mirrors TelegramClient's "ENV:VARNAME" indirection so the secret stays out of the
    // config file. Reads the machine-level env var explicitly (allowed without elevation)
    // so a token set after this process launched is still seen. Null for a stored token: that one only
    // administrators and the Agent can read.
    internal static string? ResolveToken(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return Environment.GetEnvironmentVariable(TelegramTokenStore.Variable, EnvironmentVariableTarget.Machine);
        if (raw.StartsWith("ENV:", StringComparison.Ordinal))
        {
            var name = raw[4..];
            return Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine)
                   ?? Environment.GetEnvironmentVariable(name);
        }
        return raw;
    }

    internal static bool IsTokenConfigured(string? raw, string storePath) =>
        (TelegramTokenStore.IsUsedBy(raw) && TelegramTokenStore.Exists(storePath)) || !string.IsNullOrWhiteSpace(ResolveToken(raw));

    private static long? ReadPrimaryChatId(IConfiguration config)
    {
        foreach (var child in config.GetSection("telegram:allowedChatIds").GetChildren())
            if (long.TryParse(child.Value, out var id))
                return id;
        return null;
    }

    private static AgentServiceState ReadServiceState()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            return sc.Status == ServiceControllerStatus.Running // throws if not installed
                ? AgentServiceState.Running
                : AgentServiceState.Stopped;
        }
        catch
        {
            return AgentServiceState.NotInstalled;
        }
    }
}
