using LocalOpsBot.Agent.Services.Mobile;
using LocalOpsBot.Core.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Mobile;

/// <summary>Which Tray's answer the phone gets when text went to several signed-in users (#136).</summary>
public class ClipAnswersTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private static readonly TrayClipOutcome Held = new(true, true, ClipArchiver.Running);
    private static readonly TrayClipOutcome Put = new(true, false, ClipArchiver.Stopped);

    [Fact]
    public async Task A_Tray_that_put_it_on_the_clipboard_wins_over_one_that_answered_first_with_held()
    {
        var first = new TaskCompletionSource<TrayClipOutcome>();
        var second = new TaskCompletionSource<TrayClipOutcome>();
        var answer = ClipAnswers.BestAsync([first.Task, second.Task], Wait, Grace, default);

        first.SetResult(Held);
        await Task.Delay(50);
        Assert.False(answer.IsCompleted); // the other user's Tray still gets its chance
        second.SetResult(Put);

        Assert.Same(Put, await answer);
    }

    [Fact]
    public async Task Held_is_the_answer_when_the_others_cannot_do_better()
    {
        var answer = ClipAnswers.BestAsync(
            [Task.FromResult(Held), Task.FromResult(TrayClipOutcome.NotPasted)], Wait, Grace, default);
        Assert.Same(Held, await answer);
    }

    [Fact]
    public async Task Held_is_the_answer_after_the_grace_when_another_Tray_does_not_answer()
    {
        var silent = new TaskCompletionSource<TrayClipOutcome>();
        var answer = ClipAnswers.BestAsync([Task.FromResult(Held), silent.Task], Wait, TimeSpan.FromMilliseconds(100), default);

        Assert.Same(Held, await answer.WaitAsync(TimeSpan.FromSeconds(5))); // not the full ten seconds
    }

    [Fact]
    public async Task The_first_that_put_it_there_answers_at_once()
    {
        var silent = new TaskCompletionSource<TrayClipOutcome>();
        var answer = ClipAnswers.BestAsync([silent.Task, Task.FromResult(Put)], Wait, Grace, default);
        Assert.Same(Put, await answer.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Not_pasted_when_nobody_answers_in_time()
    {
        var silent = new TaskCompletionSource<TrayClipOutcome>();
        var answer = ClipAnswers.BestAsync([silent.Task], TimeSpan.FromMilliseconds(100), Grace, default);
        Assert.Same(TrayClipOutcome.NotPasted, await answer.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task The_grace_never_runs_past_the_whole_wait()
    {
        var silent = new TaskCompletionSource<TrayClipOutcome>();
        var answer = ClipAnswers.BestAsync([Task.FromResult(Held), silent.Task],
            TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(30), default);
        Assert.Same(Held, await answer.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
