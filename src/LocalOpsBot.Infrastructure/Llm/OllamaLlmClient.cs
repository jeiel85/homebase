using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalOpsBot.Core.Advisor;

namespace LocalOpsBot.Infrastructure.Llm;

/// <summary>
/// <see cref="ILlmClient"/> backed by a local Ollama server's <c>/api/generate</c> endpoint
/// (LM Studio exposes a compatible API on its own port). Nothing is bundled — the user runs
/// the server. All failure modes (server down, model not pulled, timeout) are returned as a
/// non-OK <see cref="LlmResult"/> rather than thrown.
/// </summary>
public sealed class OllamaLlmClient : ILlmClient
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly HttpClient _http;
    private readonly LlmAdvisorOptions _options;

    public OllamaLlmClient(HttpClient http, LlmAdvisorOptions options)
    {
        _http = http;
        _options = options;
    }

    public async Task<LlmResult> GenerateAsync(string prompt, CancellationToken ct, bool unloadAfter = false)
    {
        var url = $"{_options.Endpoint.TrimEnd('/')}/api/generate";
        // keep_alive keeps the model warm between calls (a cold load dominates latency for small
        // models); num_predict caps output length so generation stays fast and the reply is short.
        var payload = new
        {
            model = _options.Model,
            prompt,
            stream = false,
            // Advice has a small output budget: reasoning can consume it before any answer is emitted.
            think = false,
            keep_alive = $"{(unloadAfter ? 0 : Math.Max(0, _options.KeepAliveMinutes))}m",
            options = new { num_predict = Math.Max(1, _options.MaxTokens) }
        };

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _options.TimeoutSeconds)));

            using var response = await _http.PostAsJsonAsync(url, payload, JsonOpts, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                // Ollama replies 404 with a helpful "model not found, try pulling it" body.
                var body = await response.Content.ReadAsStringAsync(cts.Token);
                // Ollama's own "model 'x' not found"; a bare 404 is more likely a wrong endpoint than a missing model.
                var missing = (int)response.StatusCode == 404 && body.Contains("not found", StringComparison.OrdinalIgnoreCase);
                return new LlmResult(false, "",
                    $"LLM server returned {(int)response.StatusCode}. {Summarize(body, _options.Model)}",
                    missing ? AdviceErrors.ModelMissing : AdviceErrors.ServerError);
            }

            var result = await response.Content.ReadFromJsonAsync<OllamaGenerateResponse>(JsonOpts, cts.Token);
            var text = result?.Response?.Trim() ?? "";
            if (string.IsNullOrEmpty(text))
                return new LlmResult(false, "", "The LLM returned an empty response.", AdviceErrors.Empty);
            // Stopped by the num_predict budget, not by the model (#131): say so at the end, or a cut-off answer reads as
            // complete advice. The note travels with the text, so the tray, the phone, Telegram and the history all show it.
            var cut = string.Equals(result?.DoneReason, "length", StringComparison.OrdinalIgnoreCase);
            return cut
                ? new LlmResult(true, text + "…\n\n" + LocalOpsBot.Core.Localization.Strings.AdviceCutShort, null, Truncated: true)
                : new LlmResult(true, text, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new LlmResult(false, "", $"The LLM did not respond within {_options.TimeoutSeconds}s.", AdviceErrors.Timeout);
        }
        catch (HttpRequestException ex)
        {
            return new LlmResult(false, "",
                $"Could not reach a local LLM at {_options.Endpoint}. Is Ollama running? ({ex.Message})",
                AdviceErrors.Unreachable);
        }
    }

    /// <summary>A generate request with no prompt and <c>keep_alive</c> 0: Ollama only unloads the model.</summary>
    public async Task UnloadAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(UnloadTimeout);
            using var response = await _http.PostAsJsonAsync($"{_options.Endpoint.TrimEnd('/')}/api/generate",
                new { model = _options.Model, stream = false, keep_alive = 0 }, JsonOpts, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (HttpRequestException) { }
    }

    private static readonly TimeSpan UnloadTimeout = TimeSpan.FromSeconds(5);

    // Turn Ollama's error body into a short, actionable hint.
    private static string Summarize(string body, string model)
    {
        if (body.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return $"The model '{model}' may not be installed — run: ollama pull {model}";
        return body.Length <= 160 ? body.Trim() : body[..160].Trim() + "...";
    }

    private sealed record OllamaGenerateResponse(
        [property: JsonPropertyName("response")] string? Response,
        [property: JsonPropertyName("done")] bool Done,
        [property: JsonPropertyName("done_reason")] string? DoneReason = null);
}
