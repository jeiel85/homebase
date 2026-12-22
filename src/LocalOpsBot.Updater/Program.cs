using System.Globalization;
using System.Runtime.Versioning;
using LocalOpsBot.Updater;
using LocalOpsBot.UpdateSigning;

[assembly: SupportedOSPlatform("windows")]

// Asked from Windows, not read from %ProgramData%: a user's own environment variables reach this process.
var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
var homebaseData = Path.Combine(programData, "Homebase");
var logFile = Path.Combine(homebaseData, "logs", "update.log");
var host = new WindowsUpdateHost(Log);

// Every program of the user can read a command line, and start this one through the administrator prompt: no secrets in
// it, and no say in where something is written.
switch (args)
{
    // Run by the tray (through the administrator prompt) and by the service (/update). It installs over the copy of
    // Homebase it is part of; where that is can't be passed in, and neither can a key.
    case ["apply", var package, var signature]:
        var installRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;
        var installer = new UpdateInstaller(installRoot, programData,
            typeof(UpdateInstaller).Assembly.GetName().Version ?? new Version(0, 0, 0), TrustedUpdateKeys.BuiltIn, host, Log);
        return await installer.InstallAsync(package, signature) ? 0 : 1;

    // Run by the tray: the Agent's configuration, and with it the Telegram bot token if there is a new one.
    case ["config", var file, var sha256]:
        return await Saver().SaveAsync(file, sha256) ? 0 : 1;
    case ["config", var file, var sha256, var pipe, var tokenSha256]:
        return await Saver().SaveAsync(file, sha256, pipe, tokenSha256) ? 0 : 1;

    default:
        return 2;
}

ConfigSaver Saver() => new(Path.Combine(homebaseData, "config"), host, Log);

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
        // Logging never stops the work.
    }
}
