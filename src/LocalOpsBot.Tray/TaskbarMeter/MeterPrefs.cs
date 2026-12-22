using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalOpsBot.Infrastructure.Windows;
using LocalOpsBot.Tray.Services;

namespace LocalOpsBot.Tray.TaskbarMeter;

/// <summary>Where the meter sits (DECISIONS M-83).</summary>
internal enum MeterPlacement
{
    /// <summary>On the taskbar, left of the notification area: a child window of the taskbar.</summary>
    Taskbar,
    /// <summary>Floating just above the clock, see-through to clicks.</summary>
    AboveClock,
    /// <summary>On the desktop above the clock, under the icons, as if part of the wallpaper (DECISIONS M-98).</summary>
    Desktop,
}

/// <summary>How the meter looks: two lines (percentages over the network rates), one line, or bars.</summary>
internal enum MeterShape { TwoLines, OneLine, Bars }

/// <summary>
/// This Windows user's taskbar meter settings. <see cref="Offset"/> is how far, in device-independent pixels, the
/// meter was dragged left of its usual spot by the notification area (0 = right next to it). On the desktop the meter
/// sits on the monitor <see cref="DesktopScreen"/> (a device name such as <c>\\.\DISPLAY2</c>; null or gone = the
/// primary one) at <see cref="DesktopX"/>, <see cref="DesktopY"/>: 0 = left/top, 1 = right/bottom of the room it has
/// there, so it stays on screen when the resolution or scale changes (DECISIONS M-99). <see cref="DesktopMonitorId"/>
/// names that monitor itself: device names are dealt out again when monitors are plugged in, so once it is known it
/// decides alone (null in settings saved before it was kept).
/// </summary>
internal sealed record MeterSettings(
    bool Enabled = false,
    MeterPlacement Placement = MeterPlacement.Taskbar,
    MeterShape Shape = MeterShape.TwoLines,
    bool Cpu = true,
    bool Memory = true,
    bool Disk = true,
    bool Gpu = false,
    bool Network = true,
    bool Highlight = true,
    int Offset = 0,
    string? DesktopScreen = null,
    double DesktopX = 1,
    double DesktopY = 1,
    string? DesktopMonitorId = null)
{
    /// <summary>What the reader has to read for the items shown.</summary>
    [JsonIgnore]
    public MeterParts Parts =>
        (Cpu ? MeterParts.Cpu : 0) | (Memory ? MeterParts.Memory : 0) | (Disk ? MeterParts.Disk : 0)
        | (Gpu ? MeterParts.Gpu : 0) | (Network ? MeterParts.Network : 0);

    [JsonIgnore]
    public bool ShowsAnything => Parts != MeterParts.None;

    /// <summary>Whether the desktop spot was moved from its usual one (bottom right of the primary monitor).</summary>
    [JsonIgnore]
    public bool DesktopMoved => DesktopScreen is not null || DesktopX != 1 || DesktopY != 1;

    /// <summary>Whether the meter is on screen: turned on, with at least one item.</summary>
    [JsonIgnore]
    public bool Shown => Enabled && ShowsAnything;
}

/// <summary>
/// The settings in <c>%LOCALAPPDATA%\Homebase\taskbar-meter.json</c>, per Windows user, no admin needed. Read once and
/// kept; <see cref="Changed"/> fires (on the thread that changed them) after every change, from Settings, the tray menu
/// or the meter's own menu.
/// </summary>
internal static class MeterPrefs
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new KnownOrDefault<MeterPlacement>(), new KnownOrDefault<MeterShape>() },
        WriteIndented = true,
    };
    private static MeterSettings? _current;
    private static bool _memoryOnly;

    /// <summary>Tests point this elsewhere.</summary>
    internal static string? PathOverride;

    private static string PathName => PathOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Homebase", "taskbar-meter.json");

    public static event Action? Changed;

    public static MeterSettings Current
    {
        get
        {
            lock (Gate) return _current ??= Load();
        }
    }

    public static void Update(Func<MeterSettings, MeterSettings> change)
    {
        lock (Gate)
        {
            var next = change(_current ??= Load());
            if (next == _current) return;
            _current = next;
            if (!_memoryOnly) Save(next);
        }
        Changed?.Invoke();
    }

    /// <summary>Design previews: start from <paramref name="settings"/> and never touch the file.</summary>
    internal static void UseMemoryOnly(MeterSettings? settings = null)
    {
        lock (Gate)
        {
            _memoryOnly = true;
            _current = settings ?? Load();
        }
    }

    /// <summary>Tests: forget what was read.</summary>
    internal static void Reset()
    {
        lock (Gate)
        {
            _current = null;
            _memoryOnly = false;
        }
    }

    /// <summary>
    /// An enum by name; a name this version doesn't know (a newer version's, after going back) reads as the default
    /// instead of failing the whole file, which would turn the meter off and forget the rest (#175).
    /// </summary>
    private sealed class KnownOrDefault<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
                return Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var named) && Enum.IsDefined(named) ? named : default;
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n) && Enum.IsDefined(typeof(T), n))
                return (T)Enum.ToObject(typeof(T), n);
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    internal static string Serialize(MeterSettings settings) => JsonSerializer.Serialize(settings, Json);

    internal static MeterSettings Deserialize(string text)
    {
        try { return JsonSerializer.Deserialize<MeterSettings>(text, Json) ?? new MeterSettings(); }
        catch (JsonException) { return new MeterSettings(); } // a broken file just means the defaults
    }

    private static MeterSettings Load()
    {
        try
        {
            return File.Exists(PathName) ? Deserialize(File.ReadAllText(PathName)) : new MeterSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MeterSettings();
        }
    }

    private static void Save(MeterSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName, Serialize(settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TrayLog.Warn("Meter", $"Could not save the taskbar meter settings: {ex.Message}");
        }
    }
}
