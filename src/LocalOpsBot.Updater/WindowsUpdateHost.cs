using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using LocalOpsBot.Core.Telegram;

namespace LocalOpsBot.Updater;

internal sealed class WindowsUpdateHost(Action<string> log) : IUpdateHost, IConfigHost
{
    private const string ServiceName = "Homebase.Agent";

    public void CreatePrivateDirectory(string path)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        // The owner can always change the ACL, and on some PCs that would be the user, not the group.
        acl.SetOwner(admins);
        foreach (var sid in new[] { new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), admins })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (Directory.Exists(path)) throw new IOException($"Work folder already exists: {path}");
        // Created with the ACL in one step: there is no moment when others can open it.
        FileSystemAclExtensions.CreateDirectory(acl, path);
    }

    public void StopHomebase(string installRoot)
    {
        try
        {
            using var service = new ServiceController(ServiceName);
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            log($"Stopping the service: {ex.Message}"); // the copy's retries decide
        }
        WaitForExit("Homebase.Agent", Path.Combine(installRoot, "Agent"), TimeSpan.FromSeconds(30), kill: false);
        WaitForExit("Homebase.Tray", Path.Combine(installRoot, "Tray"), TimeSpan.FromSeconds(6), kill: true);
    }

    public void StartService()
    {
        using var service = new ServiceController(ServiceName);
        if (service.Status == ServiceControllerStatus.Running) return;
        if (service.Status != ServiceControllerStatus.StartPending) service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromMinutes(1));
    }

    public IDisposable KeepAwake()
    {
        var request = new AwakeRequest();
        if (request.Error is { } error) log($"Keeping Windows awake: {error}");
        return request;
    }

    public void SaveToken(string token) =>
        TelegramTokenStore.Set(TelegramTokenStore.DefaultPath, token, new TelegramTokenStore.EnvironmentVariable());

    public void RestartService()
    {
        var timeout = TimeSpan.FromMinutes(1);
        using var service = new ServiceController(ServiceName);
        try
        {
            // One that is just starting (two saves in a row) refuses to stop.
            if (service.Status == ServiceControllerStatus.StartPending) service.WaitForStatus(ServiceControllerStatus.Running, timeout);
        }
        catch (InvalidOperationException ex)
        {
            log($"No service to restart: {ex.Message}");
            return;
        }
        if (service.Status != ServiceControllerStatus.Stopped)
        {
            if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        }
        service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, timeout);
    }

    public void StartTray(string trayExe)
    {
        // /update runs in the service's session, which has no desktop; the tray comes back at the next sign-in.
        if (!Environment.UserInteractive || !File.Exists(trayExe)) return;
        try
        {
            // Through Explorer, so the tray runs as the user and not with this process's administrator rights.
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { trayExe } })?.Dispose();
        }
        catch (Exception ex)
        {
            log($"Starting the tray: {ex.Message}");
        }
    }

    private static void WaitForExit(string name, string folder, TimeSpan timeout, bool kill)
    {
        var deadline = Stopwatch.StartNew();
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (!IsIn(process, folder)) continue;
                    if (kill) process.Kill();
                    var left = timeout - deadline.Elapsed;
                    process.WaitForExit(left > TimeSpan.Zero ? left : TimeSpan.Zero);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Already gone, or not ours to touch: the copy's retries decide.
                }
            }
        }
    }

    private static bool IsIn(Process process, string folder) =>
        process.MainModule?.FileName is { } path &&
        path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
