namespace LocalOpsBot.Core;

/// <summary>
/// The PC-wide data folder. One place, because the Agent and the tray read what Homebase.Updater.exe writes. Asked from
/// Windows: the folder isn't on C: everywhere, and %ProgramData% is a variable the user can change.
/// </summary>
public static class HomebaseData
{
    public static readonly string Root =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Homebase");

    public static readonly string ConfigFile = Path.Combine(Root, "config", "appsettings.json");

    /// <summary>What Homebase.Updater.exe did.</summary>
    public static readonly string UpdaterLog = Path.Combine(Root, "logs", "update.log");
}
