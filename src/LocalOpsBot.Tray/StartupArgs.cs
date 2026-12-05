namespace LocalOpsBot.Tray;

/// <summary>
/// How <c>Homebase.Tray.exe</c> reads its command line (#139). The start it asks for — a toast click, an uninstall
/// step, a preview, Explorer's "Send to" — is named by the first argument only; the options after it are that start's
/// own and are looked up by name. A start's option that shares a name with another start (a preview's <c>--toast</c>,
/// say) can then never pick that other start.
/// </summary>
internal static class StartupArgs
{
    /// <summary>The start asked for: the first argument when it is a flag, else null (an ordinary tray start).</summary>
    public static string? Mode(IReadOnlyList<string> args) =>
        args.Count > 0 && args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : null;
}
