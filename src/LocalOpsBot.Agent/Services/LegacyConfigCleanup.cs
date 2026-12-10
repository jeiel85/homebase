using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LocalOpsBot.Agent.Services;

/// <summary>
/// Settings an older version wrote that nothing reads any more, removed from <c>appsettings.json</c> when the Agent
/// starts (#159). Today that is <c>mobile.cloudflare</c> (DECISIONS M-87): it can hold a Cloudflare Tunnel token, which
/// otherwise stayed in the file until the user pressed APPLY in Settings › Phone.
/// </summary>
internal static class LegacyConfigCleanup
{
    private static readonly JsonDocumentOptions Read = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // Korean names (a PC's display name) stay readable rather than \uXXXX.
    private static readonly JsonSerializerOptions Write = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Removes the dead sections from <paramref name="path"/>; true when the file changed. A missing or unreadable
    /// file is left alone (the Agent reports a broken config elsewhere). The new file is written beside the old one
    /// and renamed over it, so the config never goes missing and the folder's ACL applies to it.
    /// </summary>
    public static bool Run(string path)
    {
        if (!File.Exists(path)) return false;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path), documentOptions: Read);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        if (root?["mobile"] is not JsonObject mobile || !mobile.Remove("cloudflare")) return false;

        var staged = Path.Combine(Path.GetDirectoryName(path)!, "appsettings." + Guid.NewGuid().ToString("N") + ".new");
        try
        {
            File.WriteAllText(staged, root.ToJsonString(Write), new UTF8Encoding(false));
            File.Move(staged, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(staged); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
