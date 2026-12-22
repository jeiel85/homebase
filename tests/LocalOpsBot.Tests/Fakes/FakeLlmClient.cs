using LocalOpsBot.Core.Advisor;

namespace LocalOpsBot.Tests.Fakes;

public sealed class FakeLlmClient : ILlmClient
{
    public LlmResult NextResult { get; set; } = new(true, "Everything looks fine.", null);
    public string? LastPrompt { get; private set; }

    public bool LastUnloadAfter { get; private set; }
    public int Unloads { get; private set; }

    public Task<LlmResult> GenerateAsync(string prompt, CancellationToken ct, bool unloadAfter = false)
    {
        LastUnloadAfter = unloadAfter;
        LastPrompt = prompt;
        return Task.FromResult(NextResult);
    }

    public Task UnloadAsync(CancellationToken ct)
    {
        Unloads++;
        return Task.CompletedTask;
    }
}
