using System.Diagnostics;
using LocalOpsBot.Core.Mobile;

namespace LocalOpsBot.Agent.Services.Mobile;

/// <summary>
/// Picks the answer for the phone when text went to several Trays (fast user switching, #136). Each Tray applies its own
/// user's quick-receive range, so one may put quick text on its clipboard while another only holds it behind a toast.
/// </summary>
internal static class ClipAnswers
{
    /// <summary>
    /// The first answer that put the text on a clipboard. One that only held it is kept while the others get up to
    /// <paramref name="heldGrace"/> more (never past <paramref name="wait"/>) to do better; then the held one is the answer.
    /// Not pasted when none took it or none answered within <paramref name="wait"/>.
    /// </summary>
    public static async Task<TrayClipOutcome> BestAsync(
        IReadOnlyList<Task<TrayClipOutcome>> answers, TimeSpan wait, TimeSpan heldGrace, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait);
        var pending = answers.ToList();
        TrayClipOutcome? held = null;
        try
        {
            while (pending.Count > 0)
            {
                var finished = await Task.WhenAny(pending).WaitAsync(limit.Token);
                pending.Remove(finished);
                var outcome = await finished;
                if (!outcome.Ok) continue;
                if (outcome.Held != true) return outcome;
                if (held is null)
                {
                    held = outcome;
                    var left = wait - started.Elapsed;
                    if (heldGrace < left) limit.CancelAfter(heldGrace); // only ever shortens the wait
                }
            }
            return held ?? TrayClipOutcome.NotPasted;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return held ?? TrayClipOutcome.NotPasted; // no Tray did better in time
        }
    }
}
