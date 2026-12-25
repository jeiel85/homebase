using System.Security.Cryptography;
using LocalOpsBot.UpdateSigning;
using UpdateSigner;
using Xunit;

namespace LocalOpsBot.Tests.Core.Updates;

public sealed class UpdateSignatureTests : IDisposable
{
    private readonly TestUpdateKey _key = new();
    private readonly byte[] _package = [1, 2, 3, 4];

    public void Dispose() => _key.Dispose();

    [Fact]
    public async Task A_signed_package_verifies()
    {
        var signed = UpdateSignature.Verify(_key.Sign("1.2.3", _package), _key.Trusted);

        Assert.Equal(new Version(1, 2, 3), signed.Version);
        await UpdateSignature.VerifyPackageAsync(new MemoryStream(_package), signed);
    }

    [Theory]
    [InlineData("version=1.2.3", "version=9.2.3")]
    [InlineData("size=4", "size=5")]
    [InlineData("sha256=9", "sha256=8")]
    public void Changing_any_signed_line_is_refused(string from, string to)
    {
        var file = _key.Sign("1.2.3", _package);
        var changed = file.Replace(from, to);
        Assert.NotEqual(file, changed);

        Assert.Throws<UpdateSignatureException>(() => UpdateSignature.Verify(changed, _key.Trusted));
    }

    [Fact]
    public void Another_key_is_refused()
    {
        using var other = new TestUpdateKey();
        Assert.Throws<UpdateSignatureException>(() => UpdateSignature.Verify(other.Sign("1.2.3", _package), _key.Trusted));
    }

    [Fact]
    public void With_no_trusted_keys_everything_is_refused() =>
        Assert.Throws<UpdateSignatureException>(() => UpdateSignature.Verify(_key.Sign("1.2.3", _package), []));

    [Fact]
    public void Either_the_main_or_the_spare_key_is_enough()
    {
        using var spare = new TestUpdateKey();
        TrustedUpdateKey[] both = [.. _key.Trusted, .. spare.Trusted];

        UpdateSignature.Verify(_key.Sign("1.2.3", _package), both);
        UpdateSignature.Verify(spare.Sign("1.2.3", _package), both);
    }

    [Fact]
    public void Extra_lines_missing_signatures_and_other_text_are_refused()
    {
        var file = _key.Sign("1.2.3", _package);
        foreach (var bad in new[]
                 {
                     "", "<html>not found</html>", file + "version=9.9.9\n", "version=9.9.9\n" + file, file.Replace("\n", "\r\n"),
                     file[..file.IndexOf("signature=", StringComparison.Ordinal)], file + new string('\n', UpdateSignature.MaxFileLength),
                 })
            Assert.Throws<UpdateSignatureException>(() => UpdateSignature.Verify(bad, _key.Trusted));
    }

    [Fact]
    public async Task Another_package_is_refused()
    {
        var signed = UpdateSignature.Verify(_key.Sign("1.2.3", _package), _key.Trusted);

        await Assert.ThrowsAsync<UpdateSignatureException>(() => UpdateSignature.VerifyPackageAsync(new MemoryStream([1, 2, 3, 5]), signed));
        await Assert.ThrowsAsync<UpdateSignatureException>(() => UpdateSignature.VerifyPackageAsync(new MemoryStream([1, 2, 3, 4, 5]), signed));
    }

    [Fact]
    public void The_built_in_key_list_can_be_read() => Assert.NotNull(TrustedUpdateKeys.BuiltIn);

    [Fact]
    public void A_key_list_line_that_is_not_a_P256_key_is_refused()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<FormatException>(() => TrustedUpdateKeys.Parse("main AAAA"));
        Assert.Throws<FormatException>(() => TrustedUpdateKeys.Parse("main"));
        Assert.Throws<FormatException>(() => TrustedUpdateKeys.Parse($"main {Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo())}"));
    }

    [Fact]
    public void A_new_key_file_is_encrypted_and_its_public_half_verifies_what_it_signs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"homebase-test-{Guid.NewGuid():N}.pem");
        try
        {
            var line = SigningKeyFile.Create("main", path, "correct horse battery");

            Assert.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----", File.ReadAllText(path));
            Assert.Throws<ArgumentException>(() => SigningKeyFile.Open(path, "wrong password"));
            Assert.Throws<IOException>(() => { SigningKeyFile.Create("main", path, "correct horse battery"); });
            using var key = SigningKeyFile.Open(path, "correct horse battery");
            var file = UpdateSignature.Sign(new SignedUpdate(new Version(1, 2, 3), 4, new string('a', 64)), key);
            UpdateSignature.Verify(file, TrustedUpdateKeys.Parse($"# comment\n\n{line}\n"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_saved_password_opens_the_key_and_is_not_kept_in_the_clear()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pem = Path.Combine(Path.GetTempPath(), $"homebase-test-{Guid.NewGuid():N}.pem");
        var saved = pem + ".password";
        try
        {
            SigningKeyFile.Create("main", pem, "correct horse battery");

            Assert.Throws<ArgumentException>(() => SavedPassword.Save(saved, pem, "wrong password"));
            Assert.False(File.Exists(saved));

            SavedPassword.Save(saved, pem, "correct horse battery");
            Assert.DoesNotContain("correct horse", File.ReadAllText(saved));
            Assert.DoesNotContain("correct horse", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(saved))));
            SigningKeyFile.Open(pem, SavedPassword.Load(saved)).Dispose();

            File.WriteAllText(saved, Convert.ToBase64String(new byte[64]));
            Assert.Throws<ArgumentException>(() => SavedPassword.Load(saved));
        }
        finally
        {
            File.Delete(pem);
            File.Delete(saved);
        }
    }
}
