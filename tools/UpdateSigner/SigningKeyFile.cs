using System.Security.Cryptography;

namespace UpdateSigner;

/// <summary>The private key: a PEM file encrypted with a password (PKCS#8, AES-256, PBKDF2).</summary>
internal static class SigningKeyFile
{
    public const int MinPasswordLength = 12;
    // OWASP's current figure for PBKDF2-HMAC-SHA256; it slows down guessing the password of a stolen file.
    private const int Iterations = 600_000;

    /// <summary>Creates a key, writes it to <paramref name="path"/> and returns the trusted-update-keys.txt line for it.</summary>
    public static string Create(string name, string path, string password)
    {
        if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("The key name may only have letters, digits and '-'.");
        if (password.Length < MinPasswordLength)
            throw new ArgumentException($"The password needs at least {MinPasswordLength} characters.");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = key.ExportEncryptedPkcs8PrivateKeyPem(password,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, Iterations));
        // CreateNew: never over an existing key.
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
            writer.Write(pem + "\n");
        return $"{name} {Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())}";
    }

    public static ECDsa Open(string path, string password)
    {
        var key = ECDsa.Create();
        try
        {
            key.ImportFromEncryptedPem(File.ReadAllText(path), password);
            return key;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            key.Dispose();
            throw new ArgumentException("The key file could not be opened: wrong password, or not an encrypted key file.", ex);
        }
    }
}
