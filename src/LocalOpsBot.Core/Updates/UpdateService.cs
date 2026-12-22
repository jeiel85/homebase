using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LocalOpsBot.UpdateSigning;

namespace LocalOpsBot.Core.Updates;

public enum UpdateCheckErrorKind { Network, Timeout, RateLimit, ApiError, Integrity }

public sealed class UpdateCheckException : Exception
{
    public UpdateCheckErrorKind Kind { get; }
    public int? StatusCode { get; }
    public DateTimeOffset? RetryAtLocal { get; }

    public UpdateCheckException(UpdateCheckErrorKind kind, string message, int? statusCode = null, DateTimeOffset? retryAt = null)
        : base(message) { Kind = kind; StatusCode = statusCode; RetryAtLocal = retryAt; }
}

public sealed record UpdateInfo(
    Version Version,
    string DownloadUrl,
    string? SignatureUrl,
    string ReleaseNotes,
    DateTimeOffset PublishedAt);

/// <summary>A downloaded package whose signature was verified, and the signature file, which the updater checks again.</summary>
public sealed record DownloadedUpdate(string Path, string SignaturePath);

public sealed class UpdateService
{
    private static readonly Version CurrentVersion = typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 1, 0);
    private const string RepoOwner = "jeiel85";
    private const string RepoName = "homebase";

    private readonly HttpClient _http;
    private readonly IReadOnlyList<TrustedUpdateKey> _trustedKeys;

    public UpdateService(HttpClient http) : this(http, TrustedUpdateKeys.BuiltIn) { }

    /// <summary>For tests: keys other than the built-in ones.</summary>
    internal UpdateService(HttpClient http, IReadOnlyList<TrustedUpdateKey> trustedKeys) => (_http, _trustedKeys) = (http, trustedKeys);

    public string GetCurrentVersionString() => CurrentVersion.ToString(3);

    public async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken ct)
    {
        var url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=30";
        HttpResponseMessage response;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            response = await _http.GetAsync(url, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UpdateCheckException(UpdateCheckErrorKind.Timeout, "GitHub API timed out");
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateCheckException(UpdateCheckErrorKind.Network, $"Network error: {ex.Message}");
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden && response.Headers.Contains("X-RateLimit-Reset"))
        {
            var resetUnix = response.Headers.GetValues("X-RateLimit-Reset").FirstOrDefault();
            if (long.TryParse(resetUnix, out var unix))
            {
                var retryAt = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
                throw new UpdateCheckException(UpdateCheckErrorKind.RateLimit, $"Rate limited until {retryAt:HH:mm}", retryAt: retryAt);
            }
        }

        if (!response.IsSuccessStatusCode)
            throw new UpdateCheckException(UpdateCheckErrorKind.ApiError, $"GitHub API returned {(int)response.StatusCode}", (int)response.StatusCode);

        var releases = await response.Content.ReadFromJsonAsync<GitHubRelease[]>(ct) ?? [];
        var latest = releases
            .Where(r => !r.Draft && !r.Prerelease)
            .Select(r =>
            {
                var tag = r.TagName ?? "";
                var verStr = Regex.Match(tag, @"\d+\.\d+\.\d+").Value;
                if (Version.TryParse(verStr, out var ver) && ver > CurrentVersion)
                {
                    // Target the combined installer package explicitly. Releases can carry
                    // several .zip assets, so matching "the first .zip" is order-dependent
                    // and unreliable — pin to the exact name the release workflow produces.
                    var setupAsset = r.Assets?.FirstOrDefault(a => string.Equals(a.Name, UpdateSignature.PackageName, StringComparison.OrdinalIgnoreCase));
                    var sigAsset = r.Assets?.FirstOrDefault(a => string.Equals(a.Name, UpdateSignature.FileName, StringComparison.OrdinalIgnoreCase));
                    if (setupAsset?.BrowserDownloadUrl != null)
                        return new UpdateInfo(ver, setupAsset.BrowserDownloadUrl, sigAsset?.BrowserDownloadUrl, r.Body ?? "", r.PublishedAt);
                }
                return null;
            })
            .Where(u => u != null)
            .OrderByDescending(u => u!.Version)
            .FirstOrDefault();

        return latest;
    }

    /// <summary>
    /// Downloads the package and checks it against its signature (DECISIONS M-110). The release and its files are
    /// only as trustworthy as the GitHub account and CI; the signature is made with a key neither of them has.
    /// Throws <see cref="UpdateCheckException"/> (Integrity), leaving no file, unless everything matches.
    /// </summary>
    public async Task<DownloadedUpdate> DownloadUpdateAsync(UpdateInfo info, IProgress<int>? progress, CancellationToken ct)
    {
        // Fail closed before downloading anything: a package that cannot be verified is never installed.
        if (string.IsNullOrEmpty(info.SignatureUrl))
            throw new UpdateCheckException(UpdateCheckErrorKind.Integrity,
                $"The release has no signature ({UpdateSignature.FileName}); refusing to install an unverified package.");

        Directory.CreateDirectory(DownloadFolder);
        var package = Path.Combine(DownloadFolder, $"update_{Guid.NewGuid():N}.zip");
        var signature = package + ".sig";
        try
        {
            var signed = await FetchSignatureAsync(info, signature, ct);
            await DownloadPackageAsync(info.DownloadUrl, package, signed.Size, progress, ct);
            await using (var stream = File.OpenRead(package))
                await UpdateSignature.VerifyPackageAsync(stream, signed, ct);
            return new DownloadedUpdate(package, signature);
        }
        catch (Exception ex)
        {
            TryDelete(package);
            TryDelete(signature);
            if (ex is UpdateSignatureException) throw new UpdateCheckException(UpdateCheckErrorKind.Integrity, ex.Message);
            throw;
        }
    }

    private async Task<SignedUpdate> FetchSignatureAsync(UpdateInfo info, string path, CancellationToken ct)
    {
        string text;
        try
        {
            using var response = await _http.GetAsync(info.SignatureUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > UpdateSignature.MaxFileLength)
                throw new UpdateSignatureException("The update's signature file is not in the expected format.");
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateCheckException(UpdateCheckErrorKind.Integrity, $"Could not fetch the signature: {ex.Message}");
        }
        var signed = UpdateSignature.Verify(text, _trustedKeys);
        // An older release's files, signature included, published again under a newer version number.
        if (signed.Version != info.Version)
            throw new UpdateSignatureException($"The release says v{info.Version}, but its signature is for v{signed.Version}.");
        await File.WriteAllTextAsync(path, text, ct);
        return signed;
    }

    private async Task DownloadPackageAsync(string url, string path, long size, IProgress<int>? progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long readBytes = 0;
        int bytesRead;
        while ((bytesRead = await content.ReadAsync(buffer, ct)) > 0)
        {
            readBytes += bytesRead;
            if (readBytes > size) throw new UpdateSignatureException($"The update package is larger than the {size} bytes signed.");
            await file.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
            progress?.Report((int)(readBytes * 100 / size));
        }
    }

    internal static string DownloadFolder => Path.Combine(Path.GetTempPath(), "Homebase_Update");

    /// <summary>
    /// Removes earlier downloads; the tray and the Agent call it as they start. The updater doesn't: with administrator rights it would be deleting whatever path it was given.
    /// </summary>
    public static void CleanUpDownloads()
    {
        try
        {
            if (!Directory.Exists(DownloadFolder)) return;
            foreach (var file in Directory.EnumerateFiles(DownloadFolder, "update_*")) TryDelete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best-effort cleanup */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best-effort cleanup */ }
    }

    /// <summary>
    /// Starts the installed updater (src/LocalOpsBot.Updater), which checks the signature again on its own copy and
    /// installs it. Returns <c>true</c> once it runs; <c>false</c> if the user declined the UAC prompt (nothing changed).
    /// </summary>
    /// <param name="update">The verified download.</param>
    /// <param name="elevate">
    /// Ask for administrator rights. The tray runs without them, so it must pass <c>true</c>: installing writes
    /// Program Files and restarts the service. The Agent already runs as LocalSystem, so it leaves this <c>false</c>.
    /// </param>
    public bool ApplyUpdate(DownloadedUpdate update, bool elevate = false)
    {
        var psi = BuildApplyStartInfo(update, elevate, AppContext.BaseDirectory);
        if (!File.Exists(psi.FileName))
            throw new FileNotFoundException($"{psi.FileName} is missing. Install Homebase again with Homebase-Setup.exe.");
        try
        {
            using var process = Process.Start(psi);
            return process != null;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // 1223 = ERROR_CANCELLED: the user dismissed the UAC prompt; nothing was changed.
            return false;
        }
    }

    /// <param name="appFolder">The running app's folder: Agent or Tray, side by side in the install folder.</param>
    internal static ProcessStartInfo BuildApplyStartInfo(DownloadedUpdate update, bool elevate, string appFolder)
    {
        // In Agent, not a folder of its own: the updater before v0.75.0 copies only Agent and Tray.
        var updater = Path.GetFullPath(Path.Combine(appFolder, "..", "Agent", "Homebase.Updater.exe"));
        var psi = elevate
            ? new ProcessStartInfo(updater) { UseShellExecute = true, Verb = "runas" } // runas needs the shell
            : new ProcessStartInfo(updater) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("apply");
        psi.ArgumentList.Add(update.Path);
        psi.ArgumentList.Add(update.SignaturePath);
        return psi;
    }

    /// <summary>Windows PowerShell by full path, so no folder on a user-writable PATH can stand in for it.</summary>
    public static string PowerShellPath =>
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("published_at")] DateTimeOffset PublishedAt,
        [property: JsonPropertyName("assets")] GitHubAsset[]? Assets);

    private sealed record GitHubAsset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl);
}
