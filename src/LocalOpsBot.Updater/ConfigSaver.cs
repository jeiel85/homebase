using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using LocalOpsBot.Core.Telegram;

namespace LocalOpsBot.Updater;

/// <summary>What saving the configuration needs from Windows; tests use a fake.</summary>
internal interface IConfigHost
{
    /// <summary>Stores the Telegram bot token where only SYSTEM and Administrators can read it.</summary>
    void SaveToken(string token);
    /// <summary>Restarts the Agent, which reads its configuration as it starts; does nothing where it isn't installed.</summary>
    void RestartService();
}

/// <summary>
/// Saves the Agent's configuration for the tray, which runs without administrator rights. The service acts as SYSTEM on
/// what the configuration says, and the file is handed over in a folder every program of that user can change. So it is
/// read once, and those bytes are written only if they have the SHA-256 on the command line, which the user approved.
/// A bot token comes through a pipe, checked the same way: neither the command line nor a file ever holds it.
/// </summary>
internal sealed class ConfigSaver(string configDir, IConfigHost host, Action<string> log)
{
    private const int MaxTokenLength = 256;

    /// <summary>How long the tray has to hand over the token.</summary>
    internal TimeSpan PipeTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public async Task<bool> SaveAsync(string stagedPath, string sha256, string? pipeName = null, string? tokenSha256 = null)
    {
        string? token = null;
        try
        {
            if (!Path.IsPathFullyQualified(stagedPath)) throw new ArgumentException("The configuration's path is not a full path.");
            // Both are checked before anything is changed.
            var config = Checked(File.ReadAllBytes(stagedPath), sha256, "configuration");
            if (pipeName is not null)
            {
                token = Encoding.ASCII.GetString(Checked(await ReceiveAsync(pipeName), tokenSha256 ?? "", "bot token"));
                if (!TelegramTokenStore.IsValid(token)) throw new InvalidDataException("That is not a Telegram bot token.");
                host.SaveToken(token);
                log("Telegram bot token saved.");
            }
            Replace(config);
            log("Configuration saved.");
        }
        catch (Exception ex)
        {
            log($"Saving the configuration FAILED: {ex.Message}");
            return false;
        }
        try
        {
            host.RestartService();
            return true;
        }
        catch (Exception ex)
        {
            log($"The service did not restart: {ex.Message}");
            // The configuration is saved, and the service reads it whenever it starts next. For a token the user is
            // waiting for the bot to answer, so there it counts as a failure.
            return token is null;
        }
    }

    private static byte[] Checked(byte[] bytes, string sha256, string what) =>
        SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(sha256))
            ? bytes
            : throw new InvalidDataException($"The {what} is not the one the tray sent; nothing was changed.");

    /// <summary>One line from the tray's pipe.</summary>
    private async Task<byte[]> ReceiveAsync(string pipeName)
    {
        if (!Guid.TryParseExact(pipeName, "N", out _)) throw new ArgumentException("That is not the name of a pipe of the tray.");
        using var timeout = new CancellationTokenSource(PipeTimeout);
        // Anonymous: by default the other end, which has no administrator rights, could act with this process's.
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(timeout.Token);
        var buffer = new byte[MaxTokenLength];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await pipe.ReadAsync(buffer.AsMemory(length), timeout.Token);
            if (read == 0) break;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf((byte)'\n') is var end and >= 0) return buffer[..end];
        }
        throw new InvalidDataException("The tray did not send the bot token.");
    }

    /// <summary>
    /// Writes a new file and puts it in place with one rename: the Agent, which reloads on change, never sees the file
    /// missing or half written. A new file also gets its owner (Administrators) and access rules from here and the
    /// folder, not from an old file that a user may have created and still own.
    /// </summary>
    private void Replace(byte[] config)
    {
        Directory.CreateDirectory(configDir);
        var file = Path.Combine(configDir, "appsettings.json");
        var staged = Path.Combine(configDir, $"appsettings.{Guid.NewGuid():N}.new");
        try
        {
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(config);
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal); // a read-only file refuses the rename
            File.Move(staged, file, overwrite: true);
        }
        catch
        {
            try { File.Delete(staged); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"Left {staged}: {ex.Message}"); }
            throw;
        }
    }
}
