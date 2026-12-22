using System;
using System.Threading;
using System.Threading.Tasks;
using LocalOpsBot.Core.Advisor;
using LocalOpsBot.Core.Monitoring;
using LocalOpsBot.Tests.Fakes;
using Xunit;

namespace LocalOpsBot.Tests.Core.Advisor;

public sealed class EventLogAdvisorTests
{
    private static WindowsEventLogItem Event() =>
        new("Application", 42, 1000, "MyApp", "Error",
            new DateTimeOffset(2026, 7, 10, 12, 0, 0, TimeSpan.Zero), "PC", "The process failed.");

    private static EventLogAdvisor Advisor(FakeLlmClient llm, string language, FakeSystemMetricsCollector? metrics = null) =>
        new(new LlmAdvisorOptions { Language = language }, llm,
            metrics ?? new FakeSystemMetricsCollector(), new AdvisorAlertOptions { MemoryPercent = 90 });

    private static FakeSystemMetricsCollector Memory(double percent) => new()
    {
        NextResult = CollectorResult<SystemMetricSnapshot>.Ok(
            new SystemMetricSnapshot(DateTimeOffset.UtcNow, 10, null, null, percent, TimeSpan.Zero, "PC", null),
            DateTimeOffset.UtcNow)
    };

    [Theory]
    [InlineData(89, true)]
    [InlineData(90, false)]
    [InlineData(97, false)]
    public async Task Interpret_leaves_the_llm_alone_when_memory_is_short(double memoryPercent, bool asksLlm)
    {
        var llm = new FakeLlmClient { NextResult = new(true, "It means X.", null) };

        var r = await Advisor(llm, "English", Memory(memoryPercent)).InterpretAsync(Event(), CancellationToken.None);

        Assert.Equal(asksLlm, llm.LastPrompt is not null);
        Assert.Equal(asksLlm, r.AskedLlm);
        Assert.Equal(asksLlm ? "It means X." : null, r.Note);
        Assert.Equal(asksLlm ? null : EventInterpretation.MemoryShort, r.SkipReason);
    }

    [Fact]
    public async Task Interpret_still_works_when_memory_cannot_be_read()
    {
        var llm = new FakeLlmClient { NextResult = new(true, "It means X.", null) };
        var metrics = new FakeSystemMetricsCollector
        {
            NextResult = CollectorResult<SystemMetricSnapshot>.Fail("WMI down", DateTimeOffset.UtcNow)
        };

        Assert.Equal("It means X.", (await Advisor(llm, "English", metrics).InterpretAsync(Event(), CancellationToken.None)).Note);
    }

    [Fact]
    public async Task Interpret_returns_trimmed_llm_text_on_success()
    {
        var llm = new FakeLlmClient { NextResult = new(true, "  It means X. Check Y.  ", null) };
        var advisor = Advisor(llm, "English");

        var r = await advisor.InterpretAsync(Event(), CancellationToken.None);

        Assert.Equal("It means X. Check Y.", r.Note);
    }

    [Fact]
    public async Task Interpret_says_which_way_the_llm_failed()
    {
        var llm = new FakeLlmClient { NextResult = new(false, "", "server down", AdviceErrors.Unreachable) };

        var r = await Advisor(llm, "English").InterpretAsync(Event(), CancellationToken.None);

        Assert.Null(r.Note);
        Assert.Contains(AdviceErrors.Unreachable, r.SkipReason);
        Assert.Contains("server down", r.SkipReason);
        Assert.True(r.AskedLlm); // a timed-out request may have loaded the model
    }

    [Fact]
    public async Task Release_unloads_the_model()
    {
        var llm = new FakeLlmClient();
        await Advisor(llm, "English").ReleaseModelAsync(CancellationToken.None);
        Assert.Equal(1, llm.Unloads);
    }

    [Fact]
    public async Task Prompt_includes_event_details_and_reply_language()
    {
        var llm = new FakeLlmClient();
        var advisor = Advisor(llm, "Korean");

        await advisor.InterpretAsync(Event(), CancellationToken.None);

        Assert.Contains("Error", llm.LastPrompt);
        Assert.Contains("MyApp", llm.LastPrompt);
        Assert.Contains("1000", llm.LastPrompt);
        Assert.Contains("The process failed.", llm.LastPrompt);
        Assert.Contains("Korean", llm.LastPrompt);
    }
}
