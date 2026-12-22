using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace LocalOpsBot.Core.Mobile;

/// <summary><c>POST /api/v1/pair/proof</c>: a fresh nonce for <see cref="ConnectionProof"/>.</summary>
public sealed record PairProofRequest(int Schema, string Nonce);

public sealed record PairProofResponse(int Schema, string Proof);

/// <summary>
/// How a PC shows that it made a connection code before the code is sent to it (#78, DECISIONS M-106). The words name
/// the PC by 4 bytes of its public id, so on the tailnet, where nothing else vouches for it, any device could pose as it
/// and take the one-time pairing code.
/// <para>
/// The proof is an HMAC keyed with the pairing code, over the caller's nonce, the PC's id and the address the PC was
/// reached on. The address is what stops a device in between: it can pass the nonce on to the real PC, but the answer
/// then names the real PC's address and not the one the caller dialled. Tailscale ties each address to one device.
/// </para>
/// </summary>
public static class ConnectionProof
{
    public const string Path = "/api/v1/pair/proof";
    private const int NonceBytes = 16;
    private const int NonceChars = 22; // base64url of 16 bytes

    public static string NewNonce() => PairingService.Base64Url(RandomNumberGenerator.GetBytes(NonceBytes));

    public static bool IsNonce(string? nonce) =>
        nonce is { Length: NonceChars } && nonce.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <param name="address">The PC's own address on this connection: what it was reached on, what the caller dialled.</param>
    public static string Compute(string pairingCode, string nonce, string pcId, IPAddress address)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return PairingService.Base64Url(HMACSHA256.HashData(Encoding.UTF8.GetBytes(pairingCode),
            Encoding.UTF8.GetBytes($"homebase-code-proof-v1\n{nonce}\n{pcId}\n{ip}")));
    }

    public static bool Matches(string? proof, string pairingCode, string nonce, string pcId, IPAddress address) =>
        proof is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(proof), Encoding.UTF8.GetBytes(Compute(pairingCode, nonce, pcId, address)));
}
