using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalOpsBot.UpdateSigning;

/// <summary>What a signature vouches for: this version is exactly this package.</summary>
public sealed record SignedUpdate(Version Version, long Size, string Sha256);

/// <summary>The signature is missing, malformed, not by a trusted key, or not for this package.</summary>
public sealed class UpdateSignatureException(string message) : Exception(message);

/// <summary>
/// The Homebase-Setup.zip.sig file (DECISIONS M-110): a few plain lines, then an ECDSA P-256/SHA-256
/// signature over the bytes of those lines. The version is signed too, so an old, properly signed package
/// can't be published again under a newer version number.
/// </summary>
public static class UpdateSignature
{
    public const string PackageName = "Homebase-Setup.zip";
    public const string FileName = PackageName + ".sig";

    /// <summary>Longer files are refused unread.</summary>
    public const int MaxFileLength = 4096;

    private static readonly Regex Format = new(
        @"\A(?<signed>homebase-windows-update/1\nversion=(?<version>[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\nsize=(?<size>[0-9]{1,12})\nsha256=(?<sha256>[0-9a-f]{64})\n)signature=(?<signature>[A-Za-z0-9+/]{1,200}={0,2})\n?\z",
        RegexOptions.CultureInvariant);

    /// <summary>The contents of the .sig file for <paramref name="update"/>.</summary>
    public static string Sign(SignedUpdate update, ECDsa privateKey)
    {
        var signed = string.Create(CultureInfo.InvariantCulture,
            $"homebase-windows-update/1\nversion={update.Version.ToString(3)}\nsize={update.Size}\nsha256={update.Sha256}\n");
        var signature = privateKey.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256);
        return $"{signed}signature={Convert.ToBase64String(signature)}\n";
    }

    /// <summary>Checks the signature and returns what it vouches for; throws <see cref="UpdateSignatureException"/> otherwise.</summary>
    public static SignedUpdate Verify(string signatureFile, IEnumerable<TrustedUpdateKey> trustedKeys)
    {
        var m = signatureFile.Length <= MaxFileLength ? Format.Match(signatureFile) : Match.Empty;
        if (!m.Success) throw new UpdateSignatureException("The update's signature file is not in the expected format.");

        var signed = Encoding.ASCII.GetBytes(m.Groups["signed"].Value);
        byte[] signature;
        try { signature = Convert.FromBase64String(m.Groups["signature"].Value); }
        catch (FormatException) { throw new UpdateSignatureException("The update's signature file is not in the expected format."); }

        if (!trustedKeys.Any(k => IsSignedBy(k, signed, signature)))
            throw new UpdateSignatureException("The update is not signed with a key this copy of Homebase trusts.");

        return new SignedUpdate(
            Version.Parse(m.Groups["version"].Value),
            long.Parse(m.Groups["size"].Value, CultureInfo.InvariantCulture),
            m.Groups["sha256"].Value);
    }

    /// <summary>Checks that <paramref name="package"/> (from its current position) is the signed one.</summary>
    public static async Task VerifyPackageAsync(Stream package, SignedUpdate signed, CancellationToken ct = default)
    {
        if (package.Length != signed.Size)
            throw new UpdateSignatureException($"The update package is {package.Length} bytes, but {signed.Size} were signed.");
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(package, ct));
        if (actual != signed.Sha256)
            throw new UpdateSignatureException($"The update package is not the signed one (SHA-256 {actual}, signed {signed.Sha256}).");
    }

    private static bool IsSignedBy(TrustedUpdateKey key, byte[] data, byte[] signature)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(key.PublicKey, out _);
        return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256);
    }
}
