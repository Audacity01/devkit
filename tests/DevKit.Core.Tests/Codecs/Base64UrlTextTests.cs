using System.Text;
using DevKit.Core.Codecs;

namespace DevKit.Core.Tests.Codecs;

public sealed class Base64UrlTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Zg", "f")]
    [InlineData("Zm8", "fo")]
    [InlineData("Zm9v", "foo")]
    [InlineData("Zm9vYg", "foob")]
    [InlineData("Zm9vYmE", "fooba")]
    [InlineData("Zm9vYmFy", "foobar")]
    [InlineData("Zg==", "f")]
    [InlineData("Zm8=", "fo")]
    [InlineData("aMOpbGxvIOKYlQ", "héllo ☕")]
    public void Decodes_rfc4648_test_vectors_with_or_without_padding(string base64Url, string text)
    {
        Base64UrlText.TryDecode(base64Url, out var bytes).ShouldBeTrue();

        Encoding.UTF8.GetString(bytes).ShouldBe(text);
    }

    [Fact]
    public void Uses_the_url_safe_alphabet()
    {
        Base64UrlText.TryDecode("-_8", out var bytes).ShouldBeTrue();

        bytes.ShouldBe(new byte[] { 0xFB, 0xFF });
    }

    [Theory]
    [InlineData("+/8")]
    [InlineData("Zm9v+")]
    [InlineData("a/b")]
    [InlineData("Zm9v YmFy")]
    [InlineData("Zm9v\nYmFy")]
    [InlineData(" Zg")]
    [InlineData("Z")]
    [InlineData("Zh")]
    [InlineData("Zg=x")]
    [InlineData("Zm=v")]
    [InlineData("Zg=")]
    [InlineData("Zm9vYg=")]
    [InlineData("Zg===")]
    [InlineData("Zm9v=")]
    [InlineData("Zm9v====")]
    [InlineData("Zg%3D%3D")]
    [InlineData("é")]
    public void Rejects_text_that_is_not_base64url(string text)
    {
        Base64UrlText.TryDecode(text, out var bytes).ShouldBeFalse();

        bytes.ShouldBeNull();
    }
}
