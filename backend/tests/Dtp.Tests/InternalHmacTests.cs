using System.Text;
using Dtp.Shared.Internal;

namespace Dtp.Tests;

public class InternalHmacTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";
    private const string Timestamp = "1767225600";

    [Fact]
    public void Signature_verifies_for_matching_request()
    {
        var body = Encoding.UTF8.GetBytes("""{"attemptId":1}""");
        var sig = InternalHmac.Sign(Secret, "POST", "/sql/exec", Timestamp, body);
        Assert.True(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600, body, sig));
        // 复合签名对任何字段变化都失效
        Assert.False(InternalHmac.VerifySignature(Secret, "GET", "/sql/exec", Timestamp, 1767225600, body, sig));
        Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/internal/attempts/1/events", Timestamp, 1767225600, body, sig));
        Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600, Encoding.UTF8.GetBytes("{}"), sig));
        Assert.False(InternalHmac.VerifySignature("another-secret-that-is-32-bytes!", "POST", "/sql/exec", Timestamp, 1767225600, body, sig));
    }

    [Fact]
    public void Stale_timestamp_is_rejected()
    {
        var body = Encoding.UTF8.GetBytes("{}");
        var sig = InternalHmac.Sign(Secret, "POST", "/sql/exec", Timestamp, body);
        Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600 + 301, body, sig));
        Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600 - 301, body, sig));
        Assert.True(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600 + 299, body, sig));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("deadbeef")]
    [InlineData("not-a-timestamp")]
    public void Missing_or_malformed_signature_or_timestamp_is_rejected(string? bad)
    {
        var body = Encoding.UTF8.GetBytes("{}");
        if (bad == "not-a-timestamp")
        {
            var sig = InternalHmac.Sign(Secret, "POST", "/sql/exec", bad, body);
            Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", bad, 1767225600, body, sig));
        }
        else
        {
            Assert.False(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600, body, bad));
        }
    }

    [Fact]
    public void Signature_is_hex_and_case_insensitive_on_verify()
    {
        var body = Encoding.UTF8.GetBytes("{}");
        var sig = InternalHmac.Sign(Secret, "post", "/sql/exec", Timestamp, body);
        Assert.Equal(64, sig.Length);
        Assert.True(InternalHmac.VerifySignature(Secret, "POST", "/sql/exec", Timestamp, 1767225600, body, sig.ToUpperInvariant()));
    }
}
