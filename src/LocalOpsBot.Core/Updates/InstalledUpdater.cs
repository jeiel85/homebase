using System.Diagnostics;

namespace LocalOpsBot.Core.Updates;

/// <summary>
/// Homebase.Updater.exe (src/LocalOpsBot.Updater), the one program Homebase runs with administrator rights: it installs
/// updates and, for the tray, saves the Agent's configuration (DECISIONS M-110, M-111).
/// </summary>
public static class InstalledUpdater
{
    /// <param name="appFolder">The running app's folder: Agent or Tray, side by side in the install folder.</param>
    /// <param name="elevate">Ask for administrator rights; the Agent (LocalSystem) has them already.</param>
    /// <param name="arguments">Every program of this user can read them: no secrets.</param>
    public static ProcessStartInfo StartInfo(string appFolder, bool elevate, params string[] arguments)
    {
        // In Agent, not a folder of its own: the updater before v0.75.0 copies only Agent and Tray.
        var updater = Path.GetFullPath(Path.Combine(appFolder, "..", "Agent", "Homebase.Updater.exe"));
        var psi = elevate
            ? new ProcessStartInfo(updater) { UseShellExecute = true, Verb = "runas" } // runas needs the shell
            : new ProcessStartInfo(updater) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        return psi;
    }

    /// <summary>Starts it; <c>null</c> if the user declined the administrator prompt (nothing changed).</summary>
    public static Process? Start(ProcessStartInfo psi)
    {
        if (!File.Exists(psi.FileName))
            throw new FileNotFoundException($"{psi.FileName} is missing. Install Homebase again with Homebase-Setup.exe.");
        try
        {
            return Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return null; // ERROR_CANCELLED: the prompt was dismissed
        }
    }
}
