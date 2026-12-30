using Dtp.Shared.Internal;

namespace Dtp.Tests;

public class SandboxCredentialCipherTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";
    private const string Password = "deadbeefdeadbeefdeadbeefdeadbeef";

    [Fact]
    public void Round_trips_plaintext()
    {
        var cipher = SandboxCredentialCipher.Encrypt(Password, Secret);
        Assert.NotEqual(Password, cipher);
        Assert.DoesNotContain(Password, cipher);
        Assert.Equal(Password, SandboxCredentialCipher.Decrypt(cipher, Secret));
    }

    [Fact]
    public void Produces_different_ciphertext_each_time()
    {
        Assert.NotEqual(
            SandboxCredentialCipher.Encrypt(Password, Secret),
            SandboxCredentialCipher.Encrypt(Password, Secret));
    }

    [Fact]
    public void Wrong_secret_or_tampered_ciphertext_returns_null()
    {
        var cipher = SandboxCredentialCipher.Encrypt(Password, Secret);
        Assert.Null(SandboxCredentialCipher.Decrypt(cipher, "another-secret-another-secret-1234"));
        var bytes = Convert.FromBase64String(cipher);
        bytes[^1] ^= 0xFF;
        Assert.Null(SandboxCredentialCipher.Decrypt(Convert.ToBase64String(bytes), Secret));
        Assert.Null(SandboxCredentialCipher.Decrypt("not-base64", Secret));
        Assert.Null(SandboxCredentialCipher.Decrypt(null, Secret));
    }
}
