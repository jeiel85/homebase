using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace UpdateSigner;

/// <summary>
/// The key's password, kept for unattended signing (DECISIONS M-116). DPAPI ties the file to this Windows account on this PC, so
/// a copy of it is useless elsewhere; any program running as this account can still read it.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class SavedPassword
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Homebase.UpdateSigner.Password");

    /// <summary>Saves the password, after checking that it opens the key.</summary>
    public static void Save(string path, string keyPath, string password)
    {
        SigningKeyFile.Open(keyPath, password).Dispose();
        var secret = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllText(path, Convert.ToBase64String(secret) + "\n");
    }

    public static string Load(string path)
    {
        try
        {
            var secret = Convert.FromBase64String(File.ReadAllText(path).Trim());
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(secret, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new ArgumentException("The saved password could not be read: it belongs to another Windows account or PC, or the file is damaged.", ex);
        }
    }
}
