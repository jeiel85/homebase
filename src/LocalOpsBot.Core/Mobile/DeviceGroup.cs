namespace LocalOpsBot.Core.Mobile;

/// <summary>
/// The device group (DECISIONS M-47): connecting a device to any member means joining the group, so
/// every PC ends up linked with every other PC and every phone paired with every PC. Members introduce
/// each other by carrying a fresh one-time pairing offer from one PC to another over channels that are
/// already authenticated — no new trust is created, only extended inside the group.
/// </summary>
public static class GroupPaths
{
    /// <summary><c>GET</c>: this PC and the PCs it is linked with.</summary>
    public const string Group = "/api/v1/group";

    /// <summary>
    /// <c>POST {kind?}</c>: a fresh one-time pairing offer of this PC, for a member to hand to another. Its
    /// code pairs a PC only, unless a linked PC asks for <c>kind: phone</c> to introduce a phone (v0.60.2,
    /// see <see cref="GroupOfferRequest"/>).
    /// </summary>
    public const string Offer = "/api/v1/group/offer";

    /// <summary><c>POST {offer}</c>: link this PC to the PC behind the offer.</summary>
    public const string Join = "/api/v1/group/join";

    /// <summary><c>POST {pcId}</c>: a fresh offer of a PC this one holds a token for.</summary>
    public const string Introduce = "/api/v1/group/introduce";

    /// <summary><c>POST {key}</c>: take a device out of the group on this PC.</summary>
    public const string Remove = "/api/v1/group/remove";

    /// <summary><c>POST {aliases}</c>: aliases a member set, to merge here (M-51).</summary>
    public const string Alias = "/api/v1/group/alias";
}

/// <summary>A PC of the group as one member sees it. <c>Token</c>: this member holds its token (it linked to it).</summary>
public sealed record GroupMember(string PcId, string PcName, bool Token);

/// <summary>
/// <c>GET /api/v1/group</c>: the answering PC (<c>PcId</c>, <c>PcName</c>), the other PCs it is linked
/// with either way, what was taken out of the group lately (<see cref="GroupRemoval"/>), the group's
/// aliases (v0.38.0, <see cref="DeviceAlias"/>, cleared ones included), and what a person let back in after a
/// removal (<c>Readmitted</c>, v0.74.4, M-104: the later of the two decisions holds; older members ignore it).
/// </summary>
public sealed record GroupResponse(
    int Schema,
    string PcId,
    string PcName,
    IReadOnlyList<GroupMember> Pcs,
    IReadOnlyList<GroupRemoval>? Removed = null,
    IReadOnlyList<DeviceAlias>? Aliases = null,
    IReadOnlyList<GroupRemoval>? Readmitted = null);

public sealed record GroupJoinRequest(int Schema, PairingOffer Offer);

/// <summary><c>Error</c>: <c>self</c>, <c>removed</c>, <c>unreachable</c>, <c>rejected</c>, <c>off</c>.</summary>
public sealed record GroupJoinResponse(int Schema, bool Linked, bool Already, string? PcName, string? Error);

public sealed record GroupIntroduceRequest(int Schema, string PcId);

/// <summary>
/// <c>POST /api/v1/group/offer</c> body. <c>Kind</c>: the kind of device the offer's code may pair —
/// <see cref="DeviceKind.Pc"/> when absent (older members send none). A member asks for
/// <see cref="DeviceKind.Phone"/> only when a phone paired with it asked to be introduced; only a linked
/// PC may ask for that (the group already trusts its PCs to introduce, M-47; DECISIONS M-77).
/// </summary>
public sealed record GroupOfferRequest(int Schema, string? Kind = null)
{
    /// <summary>The kind the offer's code pairs: a phone only when asked for in so many words.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string AllowedKind => string.Equals(Kind, DeviceKind.Phone, StringComparison.Ordinal) ? DeviceKind.Phone : DeviceKind.Pc;
}

public sealed record GroupRemoveRequest(int Schema, string Key);

/// <summary>
/// A device taken out of the group (or let back in, M-104), told to the others for <see cref="GroupTombstones.Keep"/>
/// so a member that was offline meanwhile does not bring it back. <c>Key</c>: <c>pc:&lt;pcId&gt;</c>, or for a phone
/// <c>phone:&lt;push hash&gt;</c> or <c>phone-name:&lt;name&gt;|&lt;model&gt;</c> (phones have a different
/// device id on every PC).
/// </summary>
public sealed record GroupRemoval(string Key, DateTimeOffset At);

public static class GroupKeys
{
    public static string Pc(string pcId) => "pc:" + pcId;

    public static string PhoneByPush(string pushHash) => "phone:" + pushHash;

    public static string PhoneByName(string name, string? model) => "phone-name:" + name.Trim().ToLowerInvariant() + "|" + (model ?? "").Trim().ToLowerInvariant();

    public static string? PcIdOf(string key) => key.StartsWith("pc:", StringComparison.Ordinal) ? key[3..] : null;

    public static bool IsValid(string? key) => key is { Length: > 3 and <= 200 }
        && (key.StartsWith("pc:", StringComparison.Ordinal) || key.StartsWith("phone:", StringComparison.Ordinal)
            || key.StartsWith("phone-name:", StringComparison.Ordinal));
}

/// <summary>
/// What was taken out of the group and what a person let back in, newest decision per key. Members merge each
/// other's lists while they sync, so a removal reaches PCs that were offline when it happened (for <see cref="Keep"/>).
/// Automatic joins and introductions refuse a removed key until someone pairs it by hand (QR, link, code) — not just
/// for a week, or the phones that still know both PCs would bring it back when the week is over (DECISIONS M-104).
/// </summary>
public sealed class GroupTombstones
{
    /// <summary>How long a removal travels to the other members.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    /// <summary>How long "let back in" is kept and travels, so a member that was off for weeks still hears it.</summary>
    public static readonly TimeSpan KeepReadmitted = TimeSpan.FromDays(90);

    /// <summary>At most this many keys; the oldest decisions go first.</summary>
    public const int MaxKeys = 512;

    private readonly TimeProvider _time;
    private readonly Dictionary<string, (DateTimeOffset At, bool Removed)> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <param name="initial">This PC's own stored removals, however old.</param>
    /// <param name="readmitted">This PC's own stored re-admissions.</param>
    public GroupTombstones(TimeProvider time, IEnumerable<GroupRemoval>? initial = null, IEnumerable<GroupRemoval>? readmitted = null)
    {
        _time = time;
        MergeLocked(initial, removed: true, cutoff: DateTimeOffset.MinValue, fresh: null);
        MergeLocked(readmitted, removed: false, cutoff: time.GetUtcNow() - KeepReadmitted, fresh: null);
    }

    /// <summary>Raised after the list changed (to persist it).</summary>
    public event Action? Changed;

    /// <summary>The user took the device out.</summary>
    public void Add(string key) => Decide(key, removed: true);

    /// <summary>
    /// A person paired the device by hand: it is back in. Recorded, not just forgotten, so another member's older
    /// removal does not take it out again and the members refusing it hear that they may stop (M-104).
    /// </summary>
    public void Readmit(string key) => Decide(key, removed: false);

    private void Decide(string key, bool removed)
    {
        lock (_gate)
        {
            // Never dated before what it overrules: a member's clock may run ahead of this one's (FutureSkew).
            var now = _time.GetUtcNow();
            if (_entries.TryGetValue(key, out var old) && old.At >= now) now = old.At.AddMilliseconds(1);
            _entries[key] = (now, removed);
            TrimLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Forgets the key altogether, without telling the group anything.</summary>
    public void Clear(string key)
    {
        bool removed;
        lock (_gate) removed = _entries.Remove(key);
        if (removed) Changed?.Invoke();
    }

    /// <summary>
    /// How far ahead of this PC's clock a removal may be dated: clocks drift a little, but a removal dated weeks ahead
    /// would keep travelling past <see cref="Keep"/> and, merged back after every hand pairing, keep a device out for good (#78).
    /// The same allowance as the group's alias table (DECISIONS M-95).
    /// </summary>
    public static readonly TimeSpan FutureSkew = TimeSpan.FromDays(1);

    /// <summary>
    /// Adds what another member removed and let back in; the later decision wins per key. Returns the keys that are
    /// newly out here.
    /// </summary>
    public IReadOnlyList<string> Merge(IEnumerable<GroupRemoval> removed, IEnumerable<GroupRemoval>? readmitted = null)
    {
        var fresh = new List<string>();
        var now = _time.GetUtcNow();
        bool changed;
        lock (_gate)
        {
            changed = MergeLocked(readmitted, removed: false, now - KeepReadmitted, fresh: null);
            changed |= MergeLocked(removed, removed: true, now - Keep, fresh);
            if (changed) TrimLocked();
        }
        if (changed) Changed?.Invoke();
        return fresh;
    }

    private bool MergeLocked(IEnumerable<GroupRemoval>? other, bool removed, DateTimeOffset cutoff, List<string>? fresh)
    {
        var changed = false;
        var latest = _time.GetUtcNow() + FutureSkew;
        foreach (var r in other ?? Array.Empty<GroupRemoval>())
        {
            if (r is null || r.At < cutoff || r.At > latest || !GroupKeys.IsValid(r.Key)) continue;
            var known = _entries.TryGetValue(r.Key, out var old);
            if (known && old.At >= r.At) continue;
            if (removed && !(known && old.Removed)) fresh?.Add(r.Key);
            _entries[r.Key] = (r.At, removed);
            changed = true;
        }
        return changed;
    }

    /// <summary>Whether the device is out until someone pairs it by hand.</summary>
    public bool IsRemoved(string key)
    {
        lock (_gate) return _entries.TryGetValue(key, out var e) && e.Removed;
    }

    /// <summary>The removals the other members get: those of the last <see cref="Keep"/>.</summary>
    public IReadOnlyList<GroupRemoval> List() => Entries(removed: true, _time.GetUtcNow() - Keep);

    /// <summary>What was let back in, for the other members (M-104).</summary>
    public IReadOnlyList<GroupRemoval> ListReadmitted() => Entries(removed: false, _time.GetUtcNow() - KeepReadmitted);

    /// <summary>Every removal still in force, for this PC's own file.</summary>
    public IReadOnlyList<GroupRemoval> ListAll() => Entries(removed: true, DateTimeOffset.MinValue);

    private List<GroupRemoval> Entries(bool removed, DateTimeOffset cutoff)
    {
        lock (_gate)
            return _entries.Where(kv => kv.Value.Removed == removed && kv.Value.At >= cutoff)
                .Select(kv => new GroupRemoval(kv.Key, kv.Value.At)).OrderBy(r => r.At).ToList();
    }

    private void TrimLocked()
    {
        var cutoff = _time.GetUtcNow() - KeepReadmitted;
        foreach (var old in _entries.Where(kv => !kv.Value.Removed && kv.Value.At < cutoff).Select(kv => kv.Key).ToList()) _entries.Remove(old);
        if (_entries.Count <= MaxKeys) return;
        foreach (var old in _entries.OrderBy(kv => kv.Value.At).Take(_entries.Count - MaxKeys).Select(kv => kv.Key).ToList()) _entries.Remove(old);
    }
}
