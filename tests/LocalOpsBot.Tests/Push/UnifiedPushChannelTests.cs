using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LocalOpsBot.Core.Delivery;
using LocalOpsBot.Core.Mobile;
using LocalOpsBot.Core.Push;
using LocalOpsBot.Infrastructure.Push;
using LocalOpsBot.Protocol.Messaging;
using LocalOpsBot.Tests.Mobile;
using Xunit;

namespace LocalOpsBot.Tests.Push;

public class UnifiedPushChannelTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly InMemoryDeviceStore _store = new();
    private readonly CapturingHandler _http = new();
    private readonly ECDiffieHellman _phoneKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _auth = RandomNumberGenerator.GetBytes(16);
    private readonly UnifiedPushOutboundChannel _channel;
    private readonly string _deviceId;

    public UnifiedPushChannelTests()
    {
        _deviceId = _store.Add("Galaxy", "SM-S921N", PairingService.HashToken("t")).DeviceId;
        _channel = new UnifiedPushOutboundChannel(_store, new HttpClient(_http), _time, "HOME-PC");
    }

    private void Subscribe(string endpoint = "https://ntfy.sh/upAbCdEf123?up=1", IReadOnlyList<string>? muted = null, string? deviceId = null) =>
        _store.SetPushSubscription(deviceId ?? _deviceId, new PushSubscription(
            endpoint, Base64Url.Encode(WebPushEncryption.ExportUncompressed(_phoneKey)), Base64Url.Encode(_auth), _time.GetUtcNow(), muted));

    [Fact]
    public async Task A_category_muted_on_every_phone_is_a_success_without_sending()
    {
        Subscribe(muted: ["process_watch"]);

        var result = await _channel.SendAsync(Alert(category: "process_watch"), default);

        // Success, so the router does not fall back to Telegram for something the user turned off.
        Assert.True(result.Success);
        Assert.Equal("skipped, every phone muted process_watch", result.Note); // the log tells it from a real push
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task A_permission_prompt_skips_a_phone_another_pc_introduced()
    {
        // It may not answer (M-105), and the prompt holds the command Claude Code wants to run. Other alerts still go to it.
        var introduced = _store.Add("Tab", "SM-X910", PairingService.HashToken("t2"), introduced: true).DeviceId;
        Subscribe("https://ntfy.sh/upDirect");
        Subscribe("https://ntfy.sh/upIntroduced", deviceId: introduced);

        Assert.True((await _channel.SendAsync(Alert(category: ClaudeHook.Category), default)).Success);
        Assert.Equal("https://ntfy.sh/upDirect", Assert.Single(_http.Requests).Uri);

        Assert.True((await _channel.SendAsync(Alert(category: "agent-waiting"), default)).Success);
        Assert.Equal(3, _http.Requests.Count);
    }

    [Fact]
    public async Task A_permission_prompt_that_would_be_cut_is_not_sent()
    {
        // Other alerts are shortened to fit; a prompt the phone can't show whole is asked on the PC (M-109).
        Subscribe();
        var body = "세션\n" + new string('가', 1500);

        var prompt = await _channel.SendAsync(Alert(category: ClaudeHook.Category, body: body), default);
        Assert.False(prompt.Success);
        Assert.Empty(_http.Requests);

        Assert.True((await _channel.SendAsync(Alert(category: "event_log", body: body), default)).Success);
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task A_phone_replaced_by_a_later_install_gets_no_notifications_but_still_gets_path_updates()
    {
        // The default "Galaxy" was paired at the epoch and not heard from since; the same phone paired again later (#123).
        var reinstall = _store.AddAt("Galaxy", "SM-S921N", PairingService.HashToken("t2"),
            DateTimeOffset.UnixEpoch.AddDays(1), null).DeviceId;
        Subscribe("https://ntfy.sh/upOld");
        Subscribe("https://ntfy.sh/upNew", deviceId: reinstall);

        var result = await _channel.SendAsync(Alert(category: "event_log"), default);

        Assert.True(result.Success);
        Assert.Equal("https://ntfy.sh/upNew", Assert.Single(_http.Requests).Uri);
        Assert.Contains(_deviceId, _channel.EndpointTargetIds()); // a phone that was only off must still find this PC
    }

    [Fact]
    public void A_phone_that_only_looks_replaced_keeps_notifications_for_a_week()
    {
        // A second phone of the same name and model that was out of reach when the other paired (independent review).
        var other = _store.AddAt("Galaxy", "SM-S921N", PairingService.HashToken("t2"), DateTimeOffset.UnixEpoch.AddDays(1), null).DeviceId;
        Subscribe("https://ntfy.sh/upOld");
        Subscribe("https://ntfy.sh/upNew", deviceId: other);

        Assert.Equal(2, PhoneReinstalls.NotificationTargets(_store, DateTimeOffset.UnixEpoch.AddDays(6)).Count);
        Assert.Equal(other, Assert.Single(PhoneReinstalls.NotificationTargets(_store, DateTimeOffset.UnixEpoch.AddDays(8))).DeviceId);
    }

    [Fact]
    public async Task A_replaced_phone_that_reports_again_gets_notifications_again()
    {
        _store.AddAt("Galaxy", "SM-S921N", PairingService.HashToken("t2"), DateTimeOffset.UnixEpoch.AddDays(1), null);
        Subscribe("https://ntfy.sh/upOld");
        Assert.False(_channel.IsAvailable);

        _store.MarkSeen(_deviceId, DateTimeOffset.UnixEpoch.AddDays(2)); // a second phone of the same name, in use

        Assert.True(_channel.IsAvailable);
        Assert.True((await _channel.SendAsync(Alert(category: "event_log"), default)).Success);
        Assert.Equal("https://ntfy.sh/upOld", Assert.Single(_http.Requests).Uri);
    }

    [Fact]
    public async Task Only_phones_that_want_the_category_get_it()
    {
        var other = _store.Add("Tablet", null, PairingService.HashToken("t2")).DeviceId;
        Subscribe("https://ntfy.sh/upPhone", muted: ["windows-toast"]);
        Subscribe("https://ntfy.sh/upTablet", deviceId: other);

        Assert.True((await _channel.SendAsync(Alert(category: "windows-toast"), default)).Success);
        Assert.Equal("https://ntfy.sh/upTablet", Assert.Single(_http.Requests).Uri);

        Assert.True((await _channel.SendAsync(Alert(category: "event_log"), default)).Success);
        Assert.Equal(3, _http.Requests.Count);
    }

    [Fact]
    public async Task A_relayed_notification_skips_the_sender_and_phones_that_already_have_it()
    {
        var tablet = _store.Add("Tablet", null, PairingService.HashToken("t2")).DeviceId;
        var other = _store.Add("Other", null, PairingService.HashToken("t3")).DeviceId;
        Subscribe("https://ntfy.sh/upPhone");                      // the sender
        Subscribe("https://ntfy.sh/upTablet", deviceId: tablet);   // also paired with the sending PC
        Subscribe("https://ntfy.sh/upOther", deviceId: other);
        var meta = new Dictionary<string, string>
        {
            [PushRelay.OriginDeviceKey] = _deviceId,
            [PushRelay.SkipHashesKey] = PushHash.Of("https://ntfy.sh/upTablet"),
        };

        var result = await _channel.SendAsync(Alert(category: "device-notification", meta: meta), default);
        Assert.True(result.Success);
        Assert.Equal("pushed to 1 phone(s): Other; 2 skipped", result.Note);
        Assert.Equal("https://ntfy.sh/upOther", Assert.Single(_http.Requests).Uri);
    }

    [Fact]
    public async Task A_relayed_notification_nobody_else_needs_is_a_success_without_sending()
    {
        Subscribe("https://ntfy.sh/upPhone");
        var meta = new Dictionary<string, string> { [PushRelay.OriginDeviceKey] = _deviceId };
        var result = await _channel.SendAsync(Alert(category: "device-notification", meta: meta), default);
        Assert.True(result.Success);
        Assert.Equal("skipped, every phone already has it", result.Note);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task The_tray_test_is_never_muted()
    {
        Subscribe(muted: ["test"]);
        Assert.True((await _channel.SendAsync(Alert(category: PushCategories.Test), default)).Success);
        Assert.Single(_http.Requests);
    }

    private static OutboundNotification Alert(OutboundPriority priority = OutboundPriority.Critical, string? body = "C: 2% free",
        IReadOnlyDictionary<string, string>? meta = null, string category = "process_watch") =>
        new(Guid.NewGuid(), category, priority, "Disk almost full", body, "k",
            MessageSensitivity.Normal, DeliveryPolicy.TelegramFallback, new DateTimeOffset(2026, 11, 13, 9, 0, 0, TimeSpan.Zero),
            Metadata: meta);

    [Fact]
    public async Task Endpoint_update_is_signed_with_the_devices_token_hash()
    {
        Subscribe();
        var endpoints = new[] { new MobileEndpoint(MobileTransport.Lan, "192.168.0.23", 47820, true, new string('a', 64)) };

        Assert.Equal(new[] { _deviceId }, await _channel.SendEndpointsAsync(endpoints, _channel.EndpointTargetIds(), default));

        var req = Assert.Single(_http.Requests);
        Assert.Equal("normal", req.Headers["Urgency"]);
        Assert.Equal("86400", req.Headers["TTL"]);
        var envelope = JsonSerializer.Deserialize<PushEndpointsEnvelope>(WebPushEncryption.Decrypt(req.Body, _phoneKey, _auth), MobileProtocol.Json)!;
        Assert.Equal(PushEndpoints.Kind, envelope.Kind);
        Assert.Equal("pc-test", envelope.PcId);
        var data = Base64Url.Decode(envelope.Data);
        // The phone holds the token "t"; its SHA-256 is the key.
        var expectedMac = HMACSHA256.HashData(SHA256.HashData(Encoding.UTF8.GetBytes("t")), data);
        Assert.Equal(Base64Url.Encode(expectedMac), envelope.Mac);
        var parsed = JsonSerializer.Deserialize<PushEndpointsData>(data, MobileProtocol.Json)!;
        Assert.Equal(endpoints, parsed.Endpoints);
        Assert.Equal(_time.GetUtcNow(), parsed.Ts);
    }

    [Fact]
    public async Task Endpoint_update_counts_only_phones_that_accepted_it()
    {
        Subscribe();
        _http.Next = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        Assert.Empty(await _channel.SendEndpointsAsync(
            new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", 47820, false) }, new[] { _deviceId }, default));
        _http.Next = () => new HttpResponseMessage(HttpStatusCode.Created);
        Assert.Empty(await _channel.SendEndpointsAsync(
            new[] { new MobileEndpoint(MobileTransport.Tailscale, "100.1.2.3", 47820, false) }, Array.Empty<string>(), default));
        Assert.Single(_http.Requests); // a device not asked for is not sent to
    }

    [Fact]
    public async Task Not_available_until_a_phone_registers()
    {
        Assert.False(_channel.IsAvailable);
        var result = await _channel.SendAsync(Alert(), default);
        Assert.Equal(OutboundFailureKind.NotConfigured, result.FailureKind);
        Subscribe();
        Assert.True(_channel.IsAvailable);
    }

    [Fact]
    public async Task Posts_an_aes128gcm_body_the_phone_can_decrypt()
    {
        Subscribe();
        var result = await _channel.SendAsync(Alert(), default);

        Assert.True(result.Success);
        var req = Assert.Single(_http.Requests);
        Assert.Equal("https://ntfy.sh/upAbCdEf123?up=1", req.Uri);
        Assert.Equal("aes128gcm", req.ContentEncoding);
        Assert.Equal("high", req.Headers["Urgency"]);
        Assert.Equal("86400", req.Headers["TTL"]);
        Assert.True(req.Body.Length <= WebPushEncryption.MaxBodyBytes);

        var message = JsonSerializer.Deserialize<PushMessage>(WebPushEncryption.Decrypt(req.Body, _phoneKey, _auth), MobileProtocol.Json)!;
        Assert.Equal(MobileProtocol.Schema, message.Schema);
        Assert.Equal("pc-test", message.PcId);
        Assert.Equal("HOME-PC", message.PcName);
        Assert.Equal(PushPriority.Critical, message.Priority);
        Assert.Equal("Disk almost full", message.Title);
        Assert.Equal("process_watch", message.Source);
        Assert.Equal(1, message.Count);
    }

    [Fact]
    public async Task Toasts_carry_their_source_app_and_count_and_a_shorter_ttl()
    {
        Subscribe();
        await _channel.SendAsync(Alert(OutboundPriority.Info, meta: new Dictionary<string, string>
        {
            ["sourceApp"] = "KakaoTalk", ["count"] = "3",
        }, category: "windows-toast"), default);

        var req = Assert.Single(_http.Requests);
        Assert.Equal("normal", req.Headers["Urgency"]);
        Assert.Equal("21600", req.Headers["TTL"]);
        var message = JsonSerializer.Deserialize<PushMessage>(WebPushEncryption.Decrypt(req.Body, _phoneKey, _auth), MobileProtocol.Json)!;
        Assert.Equal("KakaoTalk", message.Source);
        Assert.Equal(3, message.Count);
    }

    [Fact]
    public async Task A_huge_body_is_cut_to_fit_4096_bytes()
    {
        Subscribe();
        var result = await _channel.SendAsync(Alert(body: string.Concat(Enumerable.Repeat("가나다\"<>", 2000))), default);

        Assert.True(result.Success);
        var req = Assert.Single(_http.Requests);
        Assert.True(req.Body.Length <= 4096, $"body was {req.Body.Length} bytes");
        var message = JsonSerializer.Deserialize<PushMessage>(WebPushEncryption.Decrypt(req.Body, _phoneKey, _auth), MobileProtocol.Json)!;
        Assert.EndsWith("…", message.Body);
    }

    [Fact]
    public async Task Rate_limit_honours_retry_after_without_sending_again()
    {
        Subscribe();
        _http.Next = () =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return r;
        };

        var first = await _channel.SendAsync(Alert(), default);
        Assert.Equal(OutboundFailureKind.RateLimited, first.FailureKind);

        _http.Next = () => new HttpResponseMessage(HttpStatusCode.Created);
        _time.Advance(TimeSpan.FromSeconds(119));
        var during = await _channel.SendAsync(Alert(), default);
        Assert.Equal(OutboundFailureKind.RateLimited, during.FailureKind);
        Assert.Single(_http.Requests); // the blocked attempt never reached the server

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.True((await _channel.SendAsync(Alert(), default)).Success);
        Assert.Equal(2, _http.Requests.Count);
    }

    [Fact]
    public void Retry_after_defaults_to_60s_is_honored_for_a_spent_daily_quota_and_is_capped_at_a_day()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(TimeSpan.FromSeconds(60), UnifiedPushOutboundChannel.RetryAfter(new HttpResponseMessage(HttpStatusCode.TooManyRequests), now));
        // A spent daily quota (#170): wait the hours the server asks rather than knocking every hour.
        var day = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        day.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(20));
        Assert.Equal(TimeSpan.FromHours(20), UnifiedPushOutboundChannel.RetryAfter(day, now));
        var week = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        week.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromDays(7));
        Assert.Equal(TimeSpan.FromHours(24), UnifiedPushOutboundChannel.RetryAfter(week, now));
        var dated = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        dated.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(now.AddSeconds(30));
        Assert.InRange(UnifiedPushOutboundChannel.RetryAfter(dated, now).TotalSeconds, 29, 31);
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_vanished_endpoint_drops_the_subscription(HttpStatusCode status)
    {
        Subscribe();
        _http.Next = () => new HttpResponseMessage(status);

        var result = await _channel.SendAsync(Alert(), default);

        Assert.Equal(OutboundFailureKind.Expired, result.FailureKind);
        Assert.Empty(_store.PushTargets());
        Assert.False(_channel.IsAvailable);
    }

    [Fact]
    public async Task Server_errors_and_network_failures_are_transient()
    {
        Subscribe();
        _http.Next = () => new HttpResponseMessage(HttpStatusCode.BadGateway);
        Assert.Equal(OutboundFailureKind.Transient, (await _channel.SendAsync(Alert(), default)).FailureKind);
        _http.Next = () => throw new HttpRequestException("No such host is known.");
        Assert.Equal(OutboundFailureKind.Transient, (await _channel.SendAsync(Alert(), default)).FailureKind);
        Assert.Single(_store.PushTargets()); // kept: may recover
    }

    [Fact]
    public async Task Ntfy_507_means_the_phone_is_not_subscribed_and_pauses_the_endpoint()
    {
        Subscribe();
        _http.Next = () => new HttpResponseMessage((HttpStatusCode)507);

        var first = await _channel.SendAsync(Alert(), default);
        Assert.Equal(OutboundFailureKind.EndpointOffline, first.FailureKind);
        Assert.Contains("not subscribed", first.Error);

        // Not hammered while paused, and the subscription is kept: the phone may come back.
        _time.Advance(UnifiedPushOutboundChannel.NotSubscribedPause - TimeSpan.FromSeconds(1));
        var during = await _channel.SendAsync(Alert(), default);
        Assert.Equal(OutboundFailureKind.EndpointOffline, during.FailureKind);
        Assert.Single(_http.Requests);
        Assert.Single(_store.PushTargets());

        _time.Advance(TimeSpan.FromSeconds(2));
        _http.Next = () => new HttpResponseMessage(HttpStatusCode.Created);
        Assert.True((await _channel.SendAsync(Alert(), default)).Success);
        Assert.Equal(2, _http.Requests.Count);
    }

    [Fact]
    public async Task One_phone_failing_does_not_fail_the_delivery()
    {
        Subscribe("https://ntfy.sh/upGone");
        var second = _store.Add("Tablet", null, PairingService.HashToken("t2")).DeviceId;
        _store.SetPushSubscription(second, new PushSubscription("https://ntfy.sh/upOk",
            Base64Url.Encode(WebPushEncryption.ExportUncompressed(_phoneKey)), Base64Url.Encode(_auth), _time.GetUtcNow()));
        _http.Next = () => _http.Requests[^1].Uri.Contains("upGone")
            ? new HttpResponseMessage(HttpStatusCode.Gone) : new HttpResponseMessage(HttpStatusCode.Created);

        var result = await _channel.SendAsync(Alert(), default);
        Assert.True(result.Success);
        Assert.Equal("pushed to 1 phone(s): Tablet; 1 failed", result.Note); // the log names who got it (#113)
        Assert.Equal(2, _http.Requests.Count);
    }

    internal sealed record CapturedRequest(string Uri, string? ContentEncoding, Dictionary<string, string> Headers, byte[] Body);

    internal sealed class CapturingHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = new();
        public Func<HttpResponseMessage> Next { get; set; } = () => new HttpResponseMessage(HttpStatusCode.Created);

        /// <summary>When set, answers per request (by endpoint URL) instead of <see cref="Next"/>.</summary>
        public Func<string, HttpResponseMessage>? ByUri { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content is null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(ct);
            Requests.Add(new CapturedRequest(request.RequestUri!.ToString(),
                request.Content?.Headers.ContentEncoding.FirstOrDefault(), headers, body));
            return ByUri?.Invoke(request.RequestUri!.ToString()) ?? Next();
        }
    }
}

public class PushPayloadTests
{
    private static PushSubscriptionRequest Valid() => new(1, "https://ntfy.sh/upAbc?up=1",
        WebPushEncryptionTests.UaPublic, WebPushEncryptionTests.AuthSecret);

    [Fact]
    public void A_valid_subscription_passes() => Assert.Null(PushPayload.Validate(Valid()));

    [Theory]
    [InlineData("http://ntfy.sh/upAbc")]
    [InlineData("ftp://x/y")]
    [InlineData("https://user:pw@ntfy.sh/up")]
    [InlineData("not a url")]
    [InlineData("")]
    public void Endpoints_must_be_plain_https(string endpoint) =>
        Assert.NotNull(PushPayload.Validate(Valid() with { Endpoint = endpoint }));

    [Theory]
    [InlineData("https://192.168.0.10:8443/up1", "192.168.0.10")]
    [InlineData("https://100.101.1.2/up1", "100.101.1.2")]
    [InlineData("https://ntfy.local/up1", "ntfy.local")]
    public void A_private_push_server_is_named_in_the_refusal(string endpoint, string host)
    {
        // A self-hosted ntfy on the home network or tailnet: the phone and the log say why (#128).
        var error = PushPayload.Validate(Valid() with { Endpoint = endpoint });
        Assert.NotNull(error);
        Assert.Contains(host, error);
        Assert.Contains("private", error);
    }

    [Fact]
    public void Long_endpoints_wrong_schema_and_bad_keys_are_rejected()
    {
        Assert.NotNull(PushPayload.Validate(Valid() with { Endpoint = "https://ntfy.sh/" + new string('a', 1000) }));
        Assert.NotNull(PushPayload.Validate(Valid() with { Schema = 2 }));
        Assert.NotNull(PushPayload.Validate(Valid() with { P256dh = "AAAA" }));
        Assert.NotNull(PushPayload.Validate(Valid() with { Auth = "!!" }));
        Assert.NotNull(PushPayload.Validate(null));
    }

    [Fact]
    public void Serialize_keeps_small_messages_intact_and_shrinks_big_ones()
    {
        var small = new PushMessage(1, "id", "pc", "PC", "boot", "info", "Booted", "Time: now", "boot", 1, DateTimeOffset.UnixEpoch);
        Assert.Equal(small, JsonSerializer.Deserialize<PushMessage>(PushPayload.Serialize(small), MobileProtocol.Json));

        var huge = small with { Title = new string('제', 3000), Body = new string('목', 3000) };
        var bytes = PushPayload.Serialize(huge);
        Assert.True(bytes.Length <= WebPushEncryption.MaxPlaintextBytes);
        var back = JsonSerializer.Deserialize<PushMessage>(bytes, MobileProtocol.Json)!;
        Assert.EndsWith("…", back.Title);
    }
}
