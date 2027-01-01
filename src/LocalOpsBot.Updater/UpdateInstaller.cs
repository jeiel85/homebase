using System.IO.Compression;
using LocalOpsBot.UpdateSigning;

namespace LocalOpsBot.Updater;

/// <summary>What installing needs from Windows; tests use a fake.</summary>
internal interface IUpdateHost
{
    /// <summary>Creates a folder only SYSTEM and Administrators can open.</summary>
    void CreatePrivateDirectory(string path);
    /// <summary>Stops the service and the tray and waits until their files are free.</summary>
    void StopHomebase(string installRoot);
    /// <summary>Starts the service and waits until it runs; throws if it doesn't.</summary>
    void StartService();
    /// <summary>Asks Windows not to go to sleep until disposed. Never throws: an update works without it too.</summary>
    IDisposable KeepAwake();
    void StartTray(string trayExe);
}

/// <summary>
/// Installs a downloaded package over this copy of Homebase. It trusts nothing it is given: the caller (the tray)
/// runs without administrator rights, and its files are in a folder every program of that user can change. So the
/// package and signature are copied into a private folder first, and the copies are checked and installed.
/// </summary>
internal sealed class UpdateInstaller(
    string installRoot, string workParent, Version currentVersion, IReadOnlyList<TrustedUpdateKey> trustedKeys,
    IUpdateHost host, Action<string> log)
{
    internal const string UpdaterExe = "Homebase.Updater.exe";
    private const string AgentExe = "Homebase.Agent.exe";
    private const string RetiredUpdaters = "Homebase.Updater.*.old";

    /// <summary>Pause between copy attempts; a virus scanner can keep a file open for a moment.</summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Pauses between attempts to start the service, about seven minutes in all. Nothing else starts it before the next
    /// restart of Windows: its recovery actions only cover a service that crashed while running (DECISIONS M-119).
    /// </summary>
    internal IReadOnlyList<TimeSpan> ServiceRetryDelays { get; init; } =
        [.. new[] { 5, 15, 30, 60, 60, 60, 60, 60, 60 }.Select(s => TimeSpan.FromSeconds(s))];

    private bool _trayStarted;

    public async Task<bool> InstallAsync(string packagePath, string signaturePath)
    {
        var agentDir = Path.Combine(installRoot, "Agent");
        var trayDir = Path.Combine(installRoot, "Tray");
        var work = Path.Combine(workParent, "Homebase_Update_" + Guid.NewGuid().ToString("N"));
        var stopped = false;
        FileStream? running = null;
        using var awake = host.KeepAwake();
        try
        {
            log($"Installing into {installRoot}");
            if (!File.Exists(Path.Combine(agentDir, AgentExe)))
                throw new InvalidOperationException($"Homebase is not installed in {installRoot}.");
            // Two updates at once (the tray's and /update) would mix their files.
            running = new FileStream(Path.Combine(agentDir, "updater.lock"), FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);

            host.CreatePrivateDirectory(work);
            var signature = Path.Combine(work, UpdateSignature.FileName);
            var package = Path.Combine(work, UpdateSignature.PackageName);
            CopyLimited(signaturePath, signature, UpdateSignature.MaxFileLength);
            var signed = UpdateSignature.Verify(await File.ReadAllTextAsync(signature), trustedKeys);
            if (signed.Version <= new Version(currentVersion.ToString(3)))
                throw new UpdateSignatureException($"The package is v{signed.Version}, not newer than the installed v{currentVersion.ToString(3)}.");
            CopyLimited(packagePath, package, signed.Size);
            await using (var stream = File.OpenRead(package))
                await UpdateSignature.VerifyPackageAsync(stream, signed);
            log($"Signature verified: v{signed.Version}");

            var extracted = Path.Combine(work, "package");
            ZipFile.ExtractToDirectory(package, extracted);
            var newAgent = Path.Combine(extracted, "Agent");
            var newTray = Path.Combine(extracted, "Tray");
            // Without the updater in it, the package would leave this PC unable to update again.
            foreach (var exe in new[] { AgentExe, UpdaterExe })
                if (!File.Exists(Path.Combine(newAgent, exe)))
                    throw new InvalidOperationException($"The package has no {exe}.");

            log("Stopping Homebase...");
            stopped = true;
            host.StopHomebase(installRoot);

            log("Updating Agent...");
            await CopyTreeAsync(newAgent, agentDir, skip: UpdaterExe);
            if (Directory.Exists(newTray))
            {
                log("Updating Tray...");
                await CopyTreeAsync(newTray, trayDir);
            }
            // Last: its version decides what counts as newer, so an update that stopped half way can be run again.
            await ReplaceUpdaterAsync(Path.Combine(newAgent, UpdaterExe), agentDir);

            log("Starting service...");
            stopped = false;
            var started = await StartServiceAsync(trayDir);
            log(started ? "Update complete." : "The new version is installed, but the service is not running.");
            return started;
        }
        catch (Exception ex)
        {
            log($"Update FAILED: {ex.Message}");
            if (stopped) await StartServiceAsync(trayDir); // keep monitoring even when the update failed
            return false;
        }
        finally
        {
            running?.Dispose();
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"Could not remove {work}: {ex.Message}"); }
            // After a failure too: the tray that started this has already closed itself.
            StartTray(trayDir);
        }
    }

    /// <summary>
    /// Tries again when Windows gives up on the service. A laptop that goes to sleep during the update makes it miss the
    /// 30 seconds Windows allows a service to answer in.
    /// </summary>
    private async Task<bool> StartServiceAsync(string trayDir)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                host.StartService();
                return true;
            }
            catch (Exception ex)
            {
                log($"The service did not start (attempt {attempt + 1}): {ex.Message}");
            }
            if (attempt == ServiceRetryDelays.Count) return false;
            StartTray(trayDir); // don't leave the user without it for as long as this takes
            await Task.Delay(ServiceRetryDelays[attempt]);
        }
    }

    private void StartTray(string trayDir)
    {
        if (_trayStarted) return;
        _trayStarted = true;
        host.StartTray(Path.Combine(trayDir, "Homebase.Tray.exe"));
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes, so a swapped file can't fill the disk.</summary>
    private static void CopyLimited(string source, string destination, long limit)
    {
        using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (from.Length > limit) throw new UpdateSignatureException($"{Path.GetFileName(source)} is larger than expected.");
        using var to = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long total = 0;
        for (int read; (read = from.Read(buffer)) > 0;)
        {
            total += read;
            if (total > limit) throw new UpdateSignatureException($"{Path.GetFileName(source)} is larger than expected.");
            to.Write(buffer, 0, read);
        }
    }

    private async Task CopyTreeAsync(string source, string destination, string? skip = null)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (string.Equals(relative, skip, StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await RetryAsync(() => File.Copy(file, target, overwrite: true));
        }
    }

    /// <summary>A running exe can't be overwritten, but it can be renamed; the next update removes the old one.</summary>
    private async Task ReplaceUpdaterAsync(string source, string agentDir)
    {
        foreach (var old in Directory.EnumerateFiles(agentDir, RetiredUpdaters))
        {
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"Left {old}: {ex.Message}"); }
        }
        var current = Path.Combine(agentDir, UpdaterExe);
        var retired = Path.Combine(agentDir, $"Homebase.Updater.{Guid.NewGuid():N}.old");
        var hadCurrent = File.Exists(current);
        if (hadCurrent) await RetryAsync(() => File.Move(current, retired));
        try
        {
            await RetryAsync(() => File.Copy(source, current, overwrite: true));
        }
        catch when (hadCurrent)
        {
            File.Move(retired, current, overwrite: true);
            throw;
        }
    }

    private async Task RetryAsync(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                log($"Attempt {attempt} failed: {ex.Message}");
                await Task.Delay(RetryDelay);
            }
        }
    }
}
