using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace LocalOpsBot.Infrastructure.Telegram;

/// <summary>
/// Where the Telegram bot token is kept (#78, DECISIONS M-108): a file only SYSTEM and Administrators can read. It used to
/// be a machine environment variable, which every account and every program on the PC can read; with it anyone can read
/// what the bot is sent and write in its name.
/// <para>
/// The config still says <c>ENV:HOMEBASE_TELEGRAM_TOKEN</c>. That variable is now only a way in: when it is set — by an
/// earlier version, by its setup script, by hand — the Agent moves the token here at its next start and removes the variable.
/// </para>
/// Setup.ps1 and configure-telegram.ps1 write the same file.
/// </summary>
[SupportedOSPlatform("windows")]
public static class TelegramTokenStore
{
    public const string Variable = "HOMEBASE_TELEGRAM_TOKEN";

    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Homebase", "secrets", "telegram-token");

    /// <summary>Whether the config leaves the token to this store: nothing written there, or the variable's name.</summary>
    public static bool IsUsedBy(string? configured) => string.IsNullOrWhiteSpace(configured) || configured == "ENV:" + Variable;

    /// <summary>Whether a token is stored. Every user may ask this: the folder can be listed, the file can't be read.</summary>
    public static bool Exists(string path) => File.Exists(path);

    /// <summary>
    /// The token the Agent uses. One in the machine variable is newer than the stored one, so it replaces it, and the
    /// variable goes only once the file reads back the same; when that fails it stays and is used as before.
    /// </summary>
    /// <param name="mayMove">The caller is the service; a developer run reads the variable and leaves it alone.</param>
    public static string? Load(string path, IVariable variable, bool mayMove, Action<string, Exception?> note) =>
        Load(path, variable, mayMove, note, restrict: true);

    internal static string? Load(string path, IVariable variable, bool mayMove, Action<string, Exception?> note, bool restrict)
    {
        if (variable.Machine is { } set && !string.IsNullOrWhiteSpace(set))
        {
            set = set.Trim();
            if (!mayMove) return set;
            try
            {
                Save(path, set, restrict);
                if (Read(path) != set) throw new IOException("The stored token does not read back.");
                variable.Clear();
                note($"Moved the Telegram bot token from the {Variable} variable to a file only administrators can read.", null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or System.Security.SecurityException or PrivilegeNotHeldException)
            {
                note($"The Telegram bot token stays in the {Variable} variable, where every user of this PC can read it.", ex);
            }
            return set;
        }
        try
        {
            if (Read(path) is { } stored) return stored;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            note("The stored Telegram bot token could not be read.", ex);
        }
        return variable.Process;
    }

    internal static string? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var token = File.ReadAllText(path).Trim();
        return token.Length == 0 ? null : token;
    }

    /// <param name="restrict">Close the folder first; tests that don't run elevated can't.</param>
    internal static void Save(string path, string token, bool restrict)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
        if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"{folder.FullName} is a link, not a folder.");
        if (!restrict) folder.Create();
        else if (folder.Exists) folder.SetAccessControl(FolderSecurity());
        else folder.Create(FolderSecurity());

        // A new file, so it has the folder's access rules from the start, then one rename over the old one.
        var staged = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(staged, token);
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    /// <summary>SYSTEM and Administrators only, for what is inside; users may list the folder itself.</summary>
    internal static DirectorySecurity FolderSecurity()
    {
        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        s.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        var inside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        void Allow(WellKnownSidType sid, FileSystemRights rights, InheritanceFlags inherit) => s.AddAccessRule(
            new FileSystemAccessRule(new SecurityIdentifier(sid, null), rights, inherit, PropagationFlags.None, AccessControlType.Allow));
        Allow(WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl, inside);
        Allow(WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl, inside);
        Allow(WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute, InheritanceFlags.None);
        return s;
    }

    /// <summary>The environment variable, as Windows keeps it for the PC and as this process got it.</summary>
    public interface IVariable
    {
        string? Machine { get; }
        string? Process { get; }

        /// <summary>Removes both, so programs this process starts don't get it either.</summary>
        void Clear();
    }

    public sealed class EnvironmentVariable : IVariable
    {
        public string? Machine => Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.Machine);
        public string? Process => Environment.GetEnvironmentVariable(Variable);

        public void Clear()
        {
            Environment.SetEnvironmentVariable(Variable, null, EnvironmentVariableTarget.Machine);
            Environment.SetEnvironmentVariable(Variable, null);
        }
    }
}
