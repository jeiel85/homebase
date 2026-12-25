using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using LocalOpsBot.UpdateSigning;
using UpdateSigner;

const string Usage = """
    UpdateSigner new-key <name> <private-key.pem>
        Creates a signing key, encrypted with a password you type, and adds its public half to trusted-update-keys.txt.
    UpdateSigner sign <Homebase-Setup.zip> <version> <private-key.pem> [<trusted-update-keys.txt of the previous release>]
        Writes <Homebase-Setup.zip>.sig.
    UpdateSigner save-password <private-key.pem> <password-file>
        Keeps the key's password, which you type, encrypted for this Windows account. sign-saved then doesn't ask for it.
    UpdateSigner sign-saved <Homebase-Setup.zip> <version> <private-key.pem> <password-file> [<trusted-update-keys.txt of the previous release>]
        Like sign, with the saved password.
    UpdateSigner check-keys
        Fails unless at least two keys are built in. The release workflow runs this.
    """;

try
{
    switch (args)
    {
        case ["new-key", var name, var path]: return NewKey(name, Path.GetFullPath(path));
        case ["sign", var zip, var version, var key]: return await SignAsync(zip, version, key, null, AskKeyPassword);
        case ["sign", var zip, var version, var key, var previous]: return await SignAsync(zip, version, key, previous, AskKeyPassword);
        case ["save-password", var key, var file]: return SavePassword(key, Path.GetFullPath(file));
        case ["sign-saved", var zip, var version, var key, var file]: return await SignAsync(zip, version, key, null, () => LoadPassword(file));
        case ["sign-saved", var zip, var version, var key, var file, var previous]: return await SignAsync(zip, version, key, previous, () => LoadPassword(file));
        case ["check-keys"]: return CheckKeys();
        default:
            Console.Error.WriteLine(Usage);
            return 2;
    }
}
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or FormatException
                               or UpdateSignatureException or InvalidOperationException or InvalidDataException)
{
    Console.Error.WriteLine($"오류: {ex.Message}");
    return 1;
}

static int NewKey(string name, string path)
{
    var keyList = FindInRepo(Path.Combine("src", "LocalOpsBot.UpdateSigning", "trusted-update-keys.txt"));
    var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(keyList)!, "..", ".."));
    if (path.StartsWith(repo + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("비밀 키는 저장소 밖(USB 등)에 만드세요.");
    if (File.Exists(path)) throw new ArgumentException($"{path} 파일이 이미 있습니다.");
    if (TrustedUpdateKeys.Parse(File.ReadAllText(keyList)).Any(k => k.Name == name))
        throw new ArgumentException($"'{name}' 키가 이미 목록에 있습니다.");

    Console.WriteLine($"새 서명 키 '{name}' → {path}");
    var password = ReadPassword($"키 암호({SigningKeyFile.MinPasswordLength}자 이상): ");
    if (ReadPassword("한 번 더: ") != password) throw new ArgumentException("암호가 서로 다릅니다.");
    var line = SigningKeyFile.Create(name, path, password);
    var text = File.ReadAllText(keyList);
    File.AppendAllText(keyList, (text.EndsWith('\n') ? "" : "\n") + line + "\n");
    Console.WriteLine($"공개 키를 {keyList} 에 더했습니다. 이 파일은 커밋하고, 비밀 키 파일과 암호는 커밋하지 마세요.");
    return 0;
}

static int SavePassword(string keyPath, string file)
{
    if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("암호 저장은 Windows에서만 됩니다.");
    SavedPassword.Save(file, keyPath, AskKeyPassword());
    Console.WriteLine($"암호를 저장했습니다: {file}");
    Console.WriteLine("이 PC의 이 Windows 계정에서만 풀립니다. 자동 서명을 그만두려면 이 파일을 지우세요. 암호는 따로 적어 두어야 합니다.");
    return 0;
}

static string LoadPassword(string file)
{
    if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("저장한 암호는 Windows에서만 쓸 수 있습니다.");
    return SavedPassword.Load(file);
}

static string AskKeyPassword() => ReadPassword("키 암호: ");

static async Task<int> SignAsync(string zip, string versionText, string keyPath, string? previousKeys, Func<string> password)
{
    if (!Version.TryParse(versionText, out var version) || version.Build < 0 || version.Revision >= 0)
        throw new ArgumentException($"'{versionText}' 은 X.Y.Z 형식의 버전이 아닙니다.");
    // The tag names the release, the updater goes by the version stamped into the files: a mismatch would be refused or loop.
    var stamped = ReadUpdaterVersion(zip);
    if (stamped != version) throw new ArgumentException($"패키지 안의 버전은 v{stamped} 인데 v{version} 로 서명하려고 합니다.");

    SignedUpdate update;
    await using (var stream = File.OpenRead(zip))
        update = new SignedUpdate(version, stream.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream)));
    Console.WriteLine($"서명할 패키지: v{version}, {update.Size:N0}바이트, SHA-256 {update.Sha256}");

    using var key = SigningKeyFile.Open(keyPath, password());
    var signature = UpdateSignature.Sign(update, key);

    // Checked the way installed copies will: the new version's keys, and those of the version people update from.
    UpdateSignature.Verify(signature, TrustedUpdateKeys.BuiltIn);
    if (previousKeys is not null)
    {
        try { UpdateSignature.Verify(signature, TrustedUpdateKeys.Parse(File.ReadAllText(previousKeys))); }
        catch (UpdateSignatureException)
        {
            throw new ArgumentException("직전 릴리스는 이 키를 모릅니다. 새 키를 처음 넣는 릴리스는 직전 릴리스가 아는 키로 서명해야 합니다(docs/UPDATE_SIGNING.md).");
        }
    }
    await File.WriteAllTextAsync(zip + ".sig", signature);
    Console.WriteLine($"서명 파일: {zip}.sig");
    return 0;
}

static int CheckKeys()
{
    var count = TrustedUpdateKeys.BuiltIn.Select(k => Convert.ToBase64String(k.PublicKey)).Distinct().Count();
    if (count < 2) throw new InvalidOperationException(
        $"trusted-update-keys.txt has {count} key(s); a release needs the main and the spare key, or installed copies could not update any more.");
    Console.WriteLine($"{count} trusted update keys.");
    return 0;
}

static Version ReadUpdaterVersion(string zip)
{
    using var archive = ZipFile.OpenRead(zip);
    // Compress-Archive in Windows PowerShell writes '\' in entry names.
    var entry = archive.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == "Agent/Homebase.Updater.exe")
        ?? throw new ArgumentException("패키지에 Agent\\Homebase.Updater.exe 가 없습니다. 이대로 배포하면 다음 업데이트를 할 수 없습니다.");
    var temp = Path.Combine(Path.GetTempPath(), $"homebase_updater_{Guid.NewGuid():N}.bin");
    try
    {
        entry.ExtractToFile(temp);
        var info = FileVersionInfo.GetVersionInfo(temp);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }
    finally
    {
        File.Delete(temp);
    }
}

static string FindInRepo(string relative)
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        var path = Path.Combine(dir.FullName, relative);
        if (File.Exists(path)) return path;
    }
    throw new ArgumentException("homebase 저장소 폴더 안에서 실행하세요.");
}

static string ReadPassword(string prompt)
{
    if (Console.IsInputRedirected) throw new InvalidOperationException("암호는 직접 입력해야 합니다. 대화형 창에서 실행하세요.");
    Console.Write(prompt);
    var text = new StringBuilder();
    while (Console.ReadKey(intercept: true) is var k && k.Key != ConsoleKey.Enter)
    {
        if (k.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
        else if (!char.IsControl(k.KeyChar)) text.Append(k.KeyChar);
    }
    Console.WriteLine();
    return text.ToString();
}
