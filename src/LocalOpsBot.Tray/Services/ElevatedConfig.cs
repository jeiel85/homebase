using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LocalOpsBot.Core.Updates;

namespace LocalOpsBot.Tray.Services;

/// <summary>
/// Shared read/write for the Agent's admin-owned config (ProgramData). Reads happen in-process, and so do changes to the
/// JSON; Homebase.Updater.exe then writes it with administrator rights and restarts the Agent, which reads it at startup.
/// </summary>
internal static class ElevatedConfig
{
    /// <summary>
    /// The current config as a <see cref="JsonObject"/> (empty when absent). Throws when the file
    /// exists but isn't valid JSON, so a subsequent write never clobbers an unreadable config.
    /// </summary>
    public static async Task<JsonObject> ReadAsync()
    {
        if (!File.Exists(TrayConfig.ConfigPath))
            return new JsonObject();
        var text = await File.ReadAllTextAsync(TrayConfig.ConfigPath);
        return JsonNode.Parse(text) as JsonObject
               ?? throw new InvalidOperationException("The configuration file is not a JSON object.");
    }

    /// <summary>
    /// Applies <paramref name="root"/> as the new config: one administrator prompt, then the Agent restarts. Returns
    /// <c>false</c> if the user declined the prompt; throws when it could not be saved.
    /// </summary>
    public static async Task<bool> WriteAsync(JsonObject root) => await ApplyAsync(root) switch
    {
        null => false,
        0 => true,
        var code => throw new InvalidOperationException(L.CfgNotSaved(code.Value)),
    };

    /// <summary>
    /// Has Homebase.Updater.exe save <paramref name="root"/> and, when given, the Telegram bot token. Returns its exit code
    /// (0 = saved), or <c>null</c> if the user declined the administrator prompt.
    /// </summary>
    /// <remarks>
    /// The config is staged in the user's %TEMP%, which every non-elevated process of that user can change — and the Agent
    /// acts as SYSTEM on what the config says. So the updater reads the staged file once, checks its SHA-256 against the
    /// one on its command line, and writes exactly those bytes (DECISIONS M-111).
    /// </remarks>
    public static async Task<int?> ApplyAsync(JsonObject root, string? botToken = null)
    {
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            .GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var staged = Path.Combine(Path.GetTempPath(), $"homebase_cfg_{Guid.NewGuid():N}.json");
        using var token = botToken is null ? null : new SecretPipe(botToken);
        try
        {
            await File.WriteAllBytesAsync(staged, bytes);
            token?.Open();
            using var updater = InstalledUpdater.Start(StartInfo(AppContext.BaseDirectory, staged, bytes, token));
            if (updater is null) return null;
            if (token is not null) await token.SendAsync(updater);
            await updater.WaitForExitAsync();
            return updater.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(ex.Message, ex); // the updater did not start: blocked, or damaged
        }
        finally
        {
            TryDelete(staged);
        }
    }

    internal static ProcessStartInfo StartInfo(string appFolder, string stagedPath, byte[] config, SecretPipe? token)
    {
        string[] arguments = ["config", stagedPath, Convert.ToHexString(SHA256.HashData(config))];
        if (token is not null) arguments = [.. arguments, token.Name, token.Sha256];
        return InstalledUpdater.StartInfo(appFolder, elevate: true, arguments);
    }

    /// <summary>
    /// Sets <c><paramref name="section"/>.<paramref name="key"/></c> in <paramref name="root"/>, creating the
    /// section when the file has none (or it isn't an object). The Agent binds config without regard to
    /// case, and its JSON reader refuses two keys that differ only in case — so a file that spells it
    /// "LlmAdvisor"/"Model" is written under that spelling instead of gaining a second key that would stop
    /// the Agent from reading its config at all.
    /// </summary>
    internal static void SetValue(JsonObject root, string section, string key, JsonNode? value)
    {
        var sectionKey = KeyOf(root, section);
        if (root[sectionKey] is not JsonObject obj)
        {
            obj = new JsonObject();
            root[sectionKey] = obj;
        }
        obj[KeyOf(obj, key)] = value;
    }

    /// <summary>The text at <c><paramref name="section"/>.<paramref name="key"/></c>, found without regard to case; null when there is none.</summary>
    internal static string? GetString(JsonObject root, string section, string key) =>
        root[KeyOf(root, section)] is JsonObject obj && obj[KeyOf(obj, key)] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string KeyOf(JsonObject obj, string name) =>
        obj.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best-effort cleanup */ }
    }
}
