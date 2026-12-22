using System.Security.Cryptography;

namespace LocalOpsBot.UpdateSigning;

/// <summary>A public key an update may be signed with.</summary>
public sealed record TrustedUpdateKey(string Name, byte[] PublicKey);

/// <summary>The keys built into this copy of Homebase (trusted-update-keys.txt). No setting or file adds to them.</summary>
public static class TrustedUpdateKeys
{
    public static IReadOnlyList<TrustedUpdateKey> BuiltIn { get; } = LoadBuiltIn();

    /// <summary>Reads the key list. Throws <see cref="FormatException"/> on a line that is not a P-256 public key.</summary>
    public static IReadOnlyList<TrustedUpdateKey> Parse(string text)
    {
        var keys = new List<TrustedUpdateKey>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) throw new FormatException($"Not a '<name> <base64 key>' line: {line}");
            var key = new TrustedUpdateKey(parts[0], Convert.FromBase64String(parts[1]));
            try
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(key.PublicKey, out _);
                if (ecdsa.KeySize != 256) throw new FormatException($"Key '{key.Name}' is not ECDSA P-256.");
            }
            catch (CryptographicException ex)
            {
                throw new FormatException($"Key '{key.Name}' is not an ECDSA public key.", ex);
            }
            keys.Add(key);
        }
        return keys;
    }

    private static IReadOnlyList<TrustedUpdateKey> LoadBuiltIn()
    {
        using var stream = typeof(TrustedUpdateKeys).Assembly.GetManifestResourceStream("trusted-update-keys.txt")
            ?? throw new InvalidOperationException("trusted-update-keys.txt is not embedded.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
