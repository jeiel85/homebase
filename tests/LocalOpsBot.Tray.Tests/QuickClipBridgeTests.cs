using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Tray.Services.Mobile;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// Quick text (M-78) across the Tray's bridge pipe (#136): the test plays the Agent's side of the pipe with the same frames
/// the Agent sends and reads, and checks that what the Tray decided — on the clipboard, held, the Archiver's state — comes
/// back in <c>clip.done</c> for the Agent to pass on to the phone.
/// </summary>
public class QuickClipBridgeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    private sealed class FakeAgent : IAsyncDisposable
    {
        public string Name { get; } = "hb-test-bridge-" + Guid.NewGuid().ToString("N");
        public NamedPipeServerStream Server { get; }

        public FakeAgent() => Server = new NamedPipeServerStream(Name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 64 * 1024);

        public async Task<NamedPipeClientStream> ConnectAsync(CancellationToken ct)
        {
            var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(3000, ct);
            return pipe;
        }

        /// <summary>Reads frames until one with <paramref name="op"/> comes.</summary>
        public async Task<JsonObject> ReadUntilAsync(string op, CancellationToken ct)
        {
            while (true)
            {
                var frame = await MobileBridge.ReadFrameAsync(Server, ct) ?? throw new EndOfStreamException();
                if ((string?)frame["op"] == op) return frame;
            }
        }

        public ValueTask DisposeAsync() => Server.DisposeAsync();
    }

    /// <summary>Sends quick text the way the Agent does and returns the Tray's <c>clip.done</c>, read as the Agent reads it.</summary>
    private static async Task<TrayClipDone> RoundTripAsync(Func<TrayClip, Task<TrayClipOutcome>> handler, TrayClip clip)
    {
        using var cts = new CancellationTokenSource(Limit);
        await using var agent = new FakeAgent();
        var accepted = agent.Server.WaitForConnectionAsync(cts.Token);
        using var client = new MobileBridgeClient(claudeSessions: false, agent.ConnectAsync) { ClipHandler = handler };
        await accepted;

        await agent.ReadUntilAsync(MobileBridge.OpClipReady, cts.Token); // this Tray takes text
        await MobileBridge.WriteFrameAsync(agent.Server, MobileBridge.Message(MobileBridge.OpClipSet, clip, "clip-1"), cts.Token);

        var done = await agent.ReadUntilAsync(MobileBridge.OpClipDone, cts.Token);
        var payload = done["payload"]!.Deserialize<TrayClipDone>(MobileProtocol.Json)!;
        Assert.Equal("clip-1", payload.Id);
        return payload;
    }

    private static TrayClip Quick(string text = "https://www.threads.net/@someone/post/abc") =>
        new(text, "Galaxy", DeviceKind.Phone, Sensitive: false, Quick: true);

    [Fact]
    public async Task Quick_text_put_on_the_clipboard_answers_ok_not_held_with_the_Archiver_state()
    {
        TrayClip? seen = null;
        var done = await RoundTripAsync(c =>
        {
            seen = c;
            return Task.FromResult(QuickClipDecision.Pasted(true, ClipArchiver.Stopped).Outcome);
        }, Quick());

        Assert.True(seen?.Quick); // the quick flag reaches the Tray's handler
        Assert.True(done.Ok);
        Assert.False(done.Held);
        Assert.Equal(ClipArchiver.Stopped, done.Archiver);
    }

    [Fact]
    public async Task Quick_text_held_out_of_range_answers_ok_and_held()
    {
        var done = await RoundTripAsync(_ => Task.FromResult(QuickClipDecision.Held(false, stored: true, null).Outcome), Quick("plain"));

        Assert.True(done.Ok);
        Assert.True(done.Held);
        Assert.Null(done.Archiver);
    }

    [Fact]
    public async Task Quick_text_the_store_could_not_keep_answers_not_ok_so_the_phone_sends_again()
    {
        var done = await RoundTripAsync(_ => Task.FromResult(QuickClipDecision.Held(false, stored: false, null).Outcome), Quick("plain"));
        Assert.False(done.Ok);
    }

    [Fact]
    public async Task A_handler_that_throws_answers_not_ok_instead_of_leaving_the_Agent_waiting()
    {
        var done = await RoundTripAsync(_ => throw new InvalidOperationException("clipboard gone"), Quick());
        Assert.False(done.Ok);
    }
}
