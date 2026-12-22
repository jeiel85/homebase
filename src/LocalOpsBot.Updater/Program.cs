using System.Globalization;
using System.Runtime.Versioning;
using LocalOpsBot.Updater;
using LocalOpsBot.UpdateSigning;

[assembly: SupportedOSPlatform("windows")]

// Homebase.Updater.exe apply <package.zip> <package.zip.sig>
// Run by the tray (through the administrator prompt) and by the service (/update). It installs over the copy of
// Homebase it is part of; where that is can't be passed in, and neither can a key.
if (args is not ["apply", var package, var signature]) return 2;

var installRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;
// Asked from Windows, not read from %ProgramData%: a user's own environment variables reach this process.
var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
var logFile = Path.Combine(programData, "Homebase", "logs", "update.log");

var installer = new UpdateInstaller(installRoot, programData,
    typeof(UpdateInstaller).Assembly.GetName().Version ?? new Version(0, 0, 0),
    TrustedUpdateKeys.BuiltIn, new WindowsUpdateHost(Log), Log);
return await installer.InstallAsync(package, signature) ? 0 : 1;

void Log(string message)
{
    try
    {
        // Users may create files in the logs folder; don't follow a link one of them put here.
        var info = new FileInfo(logFile);
        if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        File.AppendAllText(logFile, string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}"));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // Logging never stops an update.
    }
}
