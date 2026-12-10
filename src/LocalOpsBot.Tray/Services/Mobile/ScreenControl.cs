using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LocalOpsBot.Infrastructure.Windows;
using Microsoft.Extensions.Logging.Abstractions;

namespace LocalOpsBot.Tray.Services.Mobile;

/// <summary>Whether this Windows user turned Android screen control on (DECISIONS M-91, M-92) — off by default.</summary>
internal static class ScreenControlSettings
{
    private sealed record Stored(bool Enabled);

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Tests point this elsewhere.</summary>
    internal static string PathName { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Homebase", "screen-control.json");

    /// <summary>Raised after <see cref="SetEnabled"/>, on the caller's thread.</summary>
    public static event Action? Changed;

    public static bool Enabled
    {
        get
        {
            lock (Gate)
            {
                try
                {
                    return File.Exists(PathName) && JsonSerializer.Deserialize<Stored>(File.ReadAllText(PathName), Json)?.Enabled == true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    return false; // a broken file means off
                }
            }
        }
    }

    public static void SetEnabled(bool on)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                var tmp = PathName + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(on), Json));
                File.Move(tmp, PathName, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TrayLog.Warn("ScreenControl", $"The setting couldn't be saved: {ex.Message}");
            }
        }
        Changed?.Invoke();
    }
}

/// <summary>
/// Where scrcpy and adb are (DECISIONS M-91). scrcpy is not bundled: it is found on PATH or where winget puts it, and
/// installed with winget when the user asks. One adb serves everything — Android SDK's when there is one, so a second,
/// different adb never kills the developer's adb server (and its emulator connections) to start its own.
/// </summary>
internal static class ScreenTools
{
    public const string ScrcpyPackage = "Genymobile.scrcpy";

    public sealed record Found(string? Scrcpy, string? Adb);

    public static Found Find()
    {
        var scrcpy = FindScrcpy();
        return new Found(scrcpy, FindAdb(scrcpy));
    }

    private static string? FindScrcpy()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var exe = SafeCombine(dir.Trim().Trim('"'), "scrcpy.exe");
            if (exe is not null && File.Exists(exe)) return ResolveLink(exe);
        }
        // winget's portable install: %LOCALAPPDATA%\Microsoft\WinGet\Packages\Genymobile.scrcpy_<source>\scrcpy-win64-vX.Y.Z\
        // (the PATH it adds reaches only processes started after the install, not this tray).
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        try
        {
            if (!Directory.Exists(packages)) return null;
            var dirs = Directory.GetDirectories(packages, ScrcpyPackage + "_*").SelectMany(p => Directory.GetDirectories(p, "scrcpy-win64-*"));
            return PickNewest(dirs) is { } newest && File.Exists(Path.Combine(newest, "scrcpy.exe")) ? Path.Combine(newest, "scrcpy.exe") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindAdb(string? scrcpy)
    {
        var sdkRoots = new[]
        {
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"),
        };
        foreach (var root in sdkRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var adb = SafeCombine(root, "platform-tools", "adb.exe");
            if (adb is not null && File.Exists(adb)) return adb;
        }
        if (scrcpy is not null && Path.GetDirectoryName(scrcpy) is { } dir && File.Exists(Path.Combine(dir, "adb.exe")))
            return Path.Combine(dir, "adb.exe");
        return null;
    }

    /// <summary>
    /// A PATH entry may be a symbolic link to scrcpy.exe kept elsewhere; adb and scrcpy-server sit beside the real file,
    /// so use the link's final target. Not a link, or unreadable: the path as given.
    /// </summary>
    internal static string ResolveLink(string path)
    {
        try { return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>The folder whose name ends in the highest <c>vX.Y.Z</c>; folders without a version come last.</summary>
    internal static string? PickNewest(IEnumerable<string> dirs) => dirs
        .Select(d => (Dir: d, Version: VersionOf(Path.GetFileName(d.TrimEnd('\\', '/')))))
        .OrderByDescending(x => x.Version ?? new Version(0, 0))
        .Select(x => x.Dir)
        .FirstOrDefault();

    private static Version? VersionOf(string name)
    {
        var i = name.LastIndexOf("-v", StringComparison.OrdinalIgnoreCase);
        return i >= 0 && Version.TryParse(name[(i + 2)..], out var v) ? v : null;
    }

    private static string? SafeCombine(params string[] parts)
    {
        try { return Path.Combine(parts); }
        catch (ArgumentException) { return null; }
    }

    private static (string Path, DateTime WrittenUtc, string Version)? _version;

    /// <summary>
    /// The first line of <c>scrcpy --version</c> ("scrcpy 5.0.1 &lt;…&gt;" → "5.0.1"); null when it doesn't run.
    /// Kept while the same scrcpy.exe stays in place, so opening the settings tab doesn't start scrcpy every time (#166).
    /// </summary>
    public static async Task<string?> ScrcpyVersionAsync(string scrcpy)
    {
        var written = WrittenUtc(scrcpy);
        if (_version is { } v && string.Equals(v.Path, scrcpy, StringComparison.OrdinalIgnoreCase) && v.WrittenUtc == written)
            return v.Version;
        var r = await Adb.RunAsync(scrcpy, ["--version"], TimeSpan.FromSeconds(10));
        var version = ScrcpyVersionOf(r?.Output);
        // A failed run is not kept: it may have been a moment's trouble.
        if (version is not null) _version = (scrcpy, written, version);
        return version;
    }

    internal static string? ScrcpyVersionOf(string? output)
    {
        var first = output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var parts = first?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts is { Length: >= 2 } && parts[0] == "scrcpy" ? parts[1] : null;
    }

    private static DateTime WrittenUtc(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return default; }
    }
}

/// <summary>One line of <c>adb devices -l</c>.</summary>
internal sealed record AdbDevice(string Serial, string State, string? Model);

/// <summary>One line of <c>adb mdns services</c>: a device's wireless debugging advertised on this network.</summary>
internal sealed record AdbMdnsService(string Instance, string Type, string Host, int Port)
{
    public const string ConnectType = "_adb-tls-connect._tcp";

    /// <summary>The serial adb gives a device it connected to through this service.</summary>
    public string Serial => $"{Instance}.{Type}";
}

/// <summary>Reading adb's text output — pure, so the tests pin it down.</summary>
internal static class AdbText
{
    public static IReadOnlyList<AdbDevice> Devices(string output)
    {
        var list = new List<AdbDevice>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.Ordinal) || line.StartsWith('*')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            string? model = parts.Skip(2).FirstOrDefault(p => p.StartsWith("model:", StringComparison.Ordinal))?["model:".Length..];
            list.Add(new AdbDevice(parts[0], parts[1], model));
        }
        return list;
    }

    public static IReadOnlyList<AdbMdnsService> MdnsServices(string output)
    {
        var list = new List<AdbMdnsService>();
        foreach (var raw in output.Split('\n'))
        {
            var parts = raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !parts[1].StartsWith("_adb", StringComparison.Ordinal)) continue;
            var type = parts[1].TrimEnd('.');
            if (HostPort(parts[2]) is { } hp) list.Add(new AdbMdnsService(parts[0], type, hp.Host, hp.Port));
        }
        return list;
    }

    /// <summary>"192.168.45.31:5555" → (host, port); anything else → null.</summary>
    public static (string Host, int Port)? HostPort(string s)
    {
        var i = s.LastIndexOf(':');
        if (i <= 0 || !int.TryParse(s[(i + 1)..], out var port) || port is <= 0 or > 65535) return null;
        var host = s[..i];
        return System.Net.IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? (host, port) : null;
    }

    /// <summary><c>adb connect</c> printed success ("connected to …" or "already connected to …").</summary>
    public static bool Connected(string output) =>
        output.Contains("connected to", StringComparison.OrdinalIgnoreCase)
        && !output.Contains("cannot", StringComparison.OrdinalIgnoreCase)
        && !output.Contains("failed", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>adb pair</c> printed success ("Successfully paired to …").</summary>
    public static bool Paired(string output) => output.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the device adb reached is the one Homebase knows: the app reports "Manufacturer Model"
    /// (<c>Build.MANUFACTURER Build.MODEL</c>); adb tells the model (spaces as underscores in <c>devices -l</c>).
    /// Without a reported model (older apps) nothing can be compared, so it passes.
    /// </summary>
    public static bool ModelMatches(string? reported, string? manufacturer, string? model)
    {
        if (string.IsNullOrWhiteSpace(reported)) return true;
        if (string.IsNullOrWhiteSpace(model)) return false;
        var r = Norm(reported);
        var m = Norm(model.Replace('_', ' '));
        return r == m || r.EndsWith(" " + m, StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(manufacturer) && r == Norm(manufacturer) + " " + m);
    }

    private static string Norm(string s) => string.Join(' ', s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Runs adb (and scrcpy for its version) with a time limit and the output read.</summary>
internal static class Adb
{
    public sealed record Result(int ExitCode, string Output);

    public static async Task<Result?> RunAsync(string exe, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeout);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return null;
            }
            return new Result(p.ExitCode, (await stdout + "\n" + await stderr).Trim());
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts adb's server on its own, output not captured: a server started by a captured command inherits the pipe
    /// and the read never ends. Bound to 127.0.0.1:5037 as adb's default — never <c>-a</c> (M-92).
    /// </summary>
    public static async Task<bool> StartServerAsync(string adb)
    {
        var psi = new ProcessStartInfo(adb) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("start-server");
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return false;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await p.WaitForExitAsync(cts.Token);
            return p.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return false;
        }
    }
}

/// <summary>What <see cref="ScreenControl.OpenAsync"/> ended in.</summary>
internal enum ScreenOutcome
{
    Opened,
    AlreadyOpen,
    NoScrcpy,
    NoAdb,
    /// <summary>No adb transport for this device and no address to try.</summary>
    NotFound,
    /// <summary>The device shows "Allow debugging?" for this PC, or refused it.</summary>
    Unauthorized,
    /// <summary>adb reached a device whose model is not this one's.</summary>
    WrongDevice,
    LaunchFailed,
}

internal sealed record ScreenResult(ScreenOutcome Outcome, string? Path = null, string? Detail = null);

/// <summary>
/// Opens a paired Android device's screen on this PC with scrcpy (DECISIONS M-91~M-93). Started only from this tray,
/// by the user's click — never from the Agent, the phone API or another device (M-92). Each PC uses its own adb key, so a
/// device lets in only PCs it approved itself.
/// </summary>
internal static class ScreenControl
{
    private const int LegacyPort = 5555;
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(6);

    private sealed record Session(Process Process, KillOnCloseJob? Job, DateTime StartedUtc, string Name, string Path);

    private static readonly Dictionary<string, Session> Sessions = new();
    private static readonly object Gate = new();

    /// <summary>A session started or ended; raised on a worker thread.</summary>
    public static event Action? SessionsChanged;

    public static bool IsOpen(string deviceKey)
    {
        lock (Gate) return Sessions.TryGetValue(deviceKey, out var s) && !s.Process.HasExited;
    }

    /// <summary>
    /// One adb conversation at a time (#166): [화면 제어] and the settings tab's pairing and connecting would otherwise
    /// run <c>adb connect</c>/<c>disconnect</c> together and drop each other's transport. Every adb step has its own
    /// time limit, so a holder never keeps it long; scrcpy itself runs outside it.
    /// </summary>
    private static readonly SemaphoreSlim AdbTurn = new(1, 1);

    /// <summary>The tools, looked up off the calling (UI) thread: the search walks PATH and winget's folders (#166).</summary>
    public static Task<ScreenTools.Found> FindToolsAsync() => Task.Run(ScreenTools.Find);

    public static async Task<ScreenResult> OpenAsync(string deviceKey, string name, string? reportedModel, string? lanIpv4)
    {
        if (BringToFront(deviceKey)) return new ScreenResult(ScreenOutcome.AlreadyOpen);

        var tools = await FindToolsAsync();
        if (tools.Scrcpy is null) return new ScreenResult(ScreenOutcome.NoScrcpy);
        if (tools.Adb is null) return new ScreenResult(ScreenOutcome.NoAdb);
        await AdbTurn.WaitAsync();
        try
        {
            // A second click while the first was still connecting: that one opened it.
            if (BringToFront(deviceKey)) return new ScreenResult(ScreenOutcome.AlreadyOpen);
            return await OpenLockedAsync(deviceKey, name, reportedModel, lanIpv4, tools.Scrcpy, tools.Adb);
        }
        finally
        {
            AdbTurn.Release();
        }
    }

    private static async Task<ScreenResult> OpenLockedAsync(string deviceKey, string name, string? reportedModel, string? lanIpv4,
        string scrcpy, string adb)
    {
        await Adb.StartServerAsync(adb);

        var found = await ResolveAsync(adb, reportedModel, lanIpv4);
        if (found.Outcome != ScreenOutcome.Opened) return Log(name, found);
        var serial = found.Detail!;

        // The device adb reached must be this one: an address can move to another of the user's devices (DHCP).
        var props = await Adb.RunAsync(adb, ["-s", serial, "shell", "getprop ro.product.manufacturer; getprop ro.product.model"], Step);
        var lines = props?.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        if (props is null || props.ExitCode != 0 || lines.Length < 2)
            return Log(name, new ScreenResult(ScreenOutcome.Unauthorized, found.Path));
        if (!AdbText.ModelMatches(reportedModel, lines[0], lines[1]))
        {
            // Don't keep a network connection to someone else's device open.
            if (AdbText.HostPort(serial) is not null) await Adb.RunAsync(adb, ["disconnect", serial], Step);
            return Log(name, new ScreenResult(ScreenOutcome.WrongDevice, found.Path, $"{lines[0]} {lines[1]}"));
        }

        return Launch(deviceKey, name, scrcpy, adb, serial, found.Path!);
    }

    /// <summary>
    /// The adb serial to use, in the order of M-93: a transport already connected to the device's address; the only
    /// connected device of its model (USB, or wireless under an mDNS name); its wireless debugging found on this network
    /// (mDNS); then <c>address:5555</c> for a device the user put in <c>adb tcpip</c> mode. Homebase never turns that mode
    /// on (M-92). Whatever is picked is checked against the device's model before scrcpy starts.
    /// </summary>
    private static async Task<ScreenResult> ResolveAsync(string adb, string? model, string? lan)
    {
        var devices = await ListAsync(adb);
        if (lan is not null && devices.FirstOrDefault(d => AdbText.HostPort(d.Serial)?.Host == lan) is { } byAddress)
        {
            if (byAddress.State != "offline") return Ready(byAddress, byAddress.Serial);
            // A transport left offline (the device slept, or moved networks): drop it and connect again below.
            await Adb.RunAsync(adb, ["disconnect", byAddress.Serial], Step);
            if (await ConnectAsync(adb, byAddress.Serial) is { } again) return again;
        }

        // Plugged in by USB, or already connected under its wireless-debugging name. Without a reported model nothing
        // tells devices apart, so this needs one.
        if (!string.IsNullOrWhiteSpace(model))
        {
            var same = devices.Where(d => d.State != "offline" && d.Model is not null && AdbText.ModelMatches(model, null, d.Model)).ToList();
            if (same.Count == 1) return Ready(same[0], AdbText.HostPort(same[0].Serial) is null && !same[0].Serial.Contains("._adb-tls-", StringComparison.Ordinal) ? "USB" : same[0].Serial);
        }
        if (lan is null) return new ScreenResult(ScreenOutcome.NotFound);

        var mdns = await Adb.RunAsync(adb, ["mdns", "services"], Step);
        var services = mdns is null ? [] : AdbText.MdnsServices(mdns.Output)
            .Where(s => s.Type == AdbMdnsService.ConnectType && s.Host == lan).ToList();
        foreach (var svc in services)
        {
            if (devices.FirstOrDefault(d => d.Serial == svc.Serial) is { } auto)
            {
                if (auto.State != "offline") return Ready(auto, $"{svc.Host}:{svc.Port}");
                // A stale transport under the mDNS name: drop it and connect to the endpoint advertised now.
                await Adb.RunAsync(adb, ["disconnect", auto.Serial], Step);
            }
            if (await ConnectAsync(adb, $"{svc.Host}:{svc.Port}") is { } viaMdns) return viaMdns;
        }

        return await ConnectAsync(adb, $"{lan}:{LegacyPort}") ?? new ScreenResult(ScreenOutcome.NotFound);
    }

    private static ScreenResult Ready(AdbDevice d, string path) => d.State switch
    {
        "device" => new ScreenResult(ScreenOutcome.Opened, path, d.Serial),
        "unauthorized" => new ScreenResult(ScreenOutcome.Unauthorized, path),
        _ => new ScreenResult(ScreenOutcome.NotFound, path, d.State),
    };

    private static async Task<IReadOnlyList<AdbDevice>> ListAsync(string adb) =>
        await Adb.RunAsync(adb, ["devices", "-l"], Step) is { ExitCode: 0 } r ? AdbText.Devices(r.Output) : [];

    /// <summary><c>adb connect</c>; a failed attempt is disconnected again so no "offline" entry stays behind.</summary>
    private static async Task<ScreenResult?> ConnectAsync(string adb, string target)
    {
        var r = await Adb.RunAsync(adb, ["connect", target], Step);
        if (r is not null && AdbText.Connected(r.Output))
        {
            // The device may still show "Allow debugging?" — then the state reads "unauthorized" for a moment or until answered.
            for (var i = 0; i < 4; i++)
            {
                var d = (await ListAsync(adb)).FirstOrDefault(x => x.Serial == target);
                if (d is { State: "device" or "unauthorized" }) return Ready(d, target);
                await Task.Delay(500);
            }
        }
        await Adb.RunAsync(adb, ["disconnect", target], Step);
        return null;
    }

    /// <summary>scrcpy's arguments (M-91): the window named after the device, keys typed through the device's own keyboard
    /// layout and IME (Korean included), the device's sound left on the device.</summary>
    internal static IReadOnlyList<string> ScrcpyArgs(string serial, string name) =>
        ["-s", serial, $"--window-title={name} — Homebase", "--keyboard=uhid", "--no-audio"];

    private static ScreenResult Launch(string deviceKey, string name, string scrcpy, string adb, string serial, string path)
    {
        var psi = new ProcessStartInfo(scrcpy)
        {
            UseShellExecute = false,
            CreateNoWindow = true, // scrcpy is a console program; only its own video window shows
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = System.IO.Path.GetDirectoryName(scrcpy)!,
        };
        foreach (var a in ScrcpyArgs(serial, name)) psi.ArgumentList.Add(a);
        psi.Environment["ADB"] = adb;

        var tail = new Queue<string>();
        void Keep(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (tail)
            {
                tail.Enqueue(line);
                while (tail.Count > 8) tail.Dequeue();
            }
        }

        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) { return Log(name, new ScreenResult(ScreenOutcome.LaunchFailed, path, ex.Message)); }
        if (p is null) return Log(name, new ScreenResult(ScreenOutcome.LaunchFailed, path));

        p.OutputDataReceived += (_, e) => Keep(e.Data);
        p.ErrorDataReceived += (_, e) => Keep(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        // scrcpy closes with the tray (Job Object), so nothing outlives Homebase on its own.
        var job = KillOnCloseJob.TryAssign(p, NullLogger.Instance, "scrcpy");
        var session = new Session(p, job, DateTime.UtcNow, name, path);
        lock (Gate) Sessions[deviceKey] = session;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) =>
        {
            lock (Gate)
            {
                if (Sessions.TryGetValue(deviceKey, out var s) && s.Process == p) Sessions.Remove(deviceKey);
            }
            var minutes = (DateTime.UtcNow - session.StartedUtc).TotalMinutes;
            string last;
            lock (tail) last = tail.LastOrDefault() ?? "";
            TrayLog.Info("ScreenControl", $"Ended: {name} via {path} after {minutes:0.#} min (exit {SafeExitCode(p)}). {last}");
            job?.Dispose();
            p.Dispose();
            SessionsChanged?.Invoke();
        };
        TrayLog.Info("ScreenControl", $"Started: {name} via {path} ({serial}).");
        SessionsChanged?.Invoke();
        return new ScreenResult(ScreenOutcome.Opened, path);
    }

    private static int? SafeExitCode(Process p)
    {
        try { return p.ExitCode; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Every failure is written to the tray log too (M-92: what was tried, and why it stopped).</summary>
    private static ScreenResult Log(string name, ScreenResult r)
    {
        TrayLog.Info("ScreenControl", $"Not opened: {name} — {r.Outcome}{(r.Path is null ? "" : " via " + r.Path)}{(r.Detail is null ? "" : " (" + r.Detail + ")")}.");
        return r;
    }

    private static bool BringToFront(string deviceKey)
    {
        Process? p;
        lock (Gate) p = Sessions.TryGetValue(deviceKey, out var s) && !s.Process.HasExited ? s.Process : null;
        if (p is null) return false;
        try
        {
            p.Refresh();
            if (p.MainWindowHandle != IntPtr.Zero)
            {
                ShowWindow(p.MainWindowHandle, SwRestore);
                SetForegroundWindow(p.MainWindowHandle);
            }
        }
        catch (InvalidOperationException) { return false; }
        return true;
    }

    /// <summary>Pairs this PC with a device's wireless debugging ("Pair device with pairing code").</summary>
    public static async Task<(bool Ok, string? Detail)> PairAsync(string hostPort, string code)
    {
        if ((await FindToolsAsync()).Adb is not { } adb) return (false, null);
        Adb.Result? r;
        await AdbTurn.WaitAsync();
        try
        {
            await Adb.StartServerAsync(adb);
            r = await Adb.RunAsync(adb, ["pair", hostPort, code], TimeSpan.FromSeconds(20));
        }
        finally
        {
            AdbTurn.Release();
        }
        var ok = r is not null && AdbText.Paired(r.Output);
        TrayLog.Info("ScreenControl", ok ? $"Paired with {hostPort}." : $"Pairing with {hostPort} failed.");
        return (ok, r?.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault());
    }

    /// <summary>Connects to an address the device shows (its wireless debugging screen, or <c>adb tcpip</c>).</summary>
    public static async Task<(bool Ok, string? Detail)> ConnectAddressAsync(string hostPort)
    {
        if ((await FindToolsAsync()).Adb is not { } adb) return (false, null);
        ScreenResult? r;
        await AdbTurn.WaitAsync();
        try
        {
            await Adb.StartServerAsync(adb);
            r = await ConnectAsync(adb, hostPort);
        }
        finally
        {
            AdbTurn.Release();
        }
        TrayLog.Info("ScreenControl", r is { Outcome: ScreenOutcome.Opened } ? $"Connected to {hostPort}." : $"Connecting to {hostPort}: {r?.Outcome.ToString() ?? "unreachable"}.");
        return r switch
        {
            { Outcome: ScreenOutcome.Opened } => (true, null),
            { Outcome: ScreenOutcome.Unauthorized } => (false, "unauthorized"),
            _ => (false, null),
        };
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
