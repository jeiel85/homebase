using System.IO.Compression;
using System.Security.Cryptography;
using LocalOpsBot.UpdateSigning;

namespace LocalOpsBot.Tests.Core.Updates;

/// <summary>A throwaway signing key and helpers to make packages with it.</summary>
internal sealed class TestUpdateKey : IDisposable
{
    public ECDsa Private { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public IReadOnlyList<TrustedUpdateKey> Trusted => [new TrustedUpdateKey("test", Private.ExportSubjectPublicKeyInfo())];

    public string Sign(string version, byte[] package) => UpdateSignature.Sign(
        new SignedUpdate(Version.Parse(version), package.Length, Convert.ToHexStringLower(SHA256.HashData(package))), Private);

    public static byte[] Zip(params (string Path, string Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
        return buffer.ToArray();
    }

    public void Dispose() => Private.Dispose();
}
