using System.Text;
using DevKit.Core.Codecs;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Codecs;

public sealed class Base64CodecTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "Zg==")]
    [InlineData("fo", "Zm8=")]
    [InlineData("foo", "Zm9v")]
    [InlineData("foobar", "Zm9vYmFy")]
    [InlineData("héllo ☕", "aMOpbGxvIOKYlQ==")]
    public async Task Encodes_rfc4648_test_vectors(string text, string base64)
    {
        var output = new MemoryStream();

        await Base64Codec.EncodeAsync(FromText(text), output, Ct);

        ToText(output).ShouldBe(base64 + "\n");
    }

    [Theory]
    [InlineData("Zm9vYmFy", "foobar")]
    [InlineData("Zm9vYmFy\n", "foobar")]
    [InlineData("Zm9v\r\nYmFy\r\n", "foobar")]
    [InlineData("  Zg==  ", "f")]
    [InlineData("", "")]
    public async Task Decodes_and_ignores_whitespace(string base64, string text)
    {
        var output = new MemoryStream();

        await Base64Codec.DecodeAsync(FromText(base64), output, Ct);

        ToText(output).ShouldBe(text);
    }

    [Theory]
    [InlineData("Zm9v!mFy", "The input is not valid Base64.")]
    [InlineData("Zg=x", "The input is not valid Base64.")]
    [InlineData("Zg==Zm9v", "The input is not valid Base64.")]
    [InlineData("-_8=", "The input is not valid Base64.")]
    [InlineData("Zm9vYmF", "The Base64 input is truncated: its length is not a multiple of 4.")]
    [InlineData("Z", "The Base64 input is truncated: its length is not a multiple of 4.")]
    public async Task Decode_rejects_invalid_input(string base64, string message)
    {
        var ex = await Should.ThrowAsync<FormatException>(
            () => Base64Codec.DecodeAsync(FromText(base64), new MemoryStream(), Ct));

        ex.Message.ShouldBe(message);
    }

    [Fact]
    public async Task Round_trips_large_binary_content()
    {
        var data = new byte[3 * 1024 * 1024 + 7];
        new Random(42).NextBytes(data);
        var encoded = new MemoryStream();
        await Base64Codec.EncodeAsync(new MemoryStream(data), encoded, Ct);
        encoded.Position = 0;
        var decoded = new MemoryStream();

        await Base64Codec.DecodeAsync(encoded, decoded, Ct);

        decoded.ToArray().ShouldBe(data);
        ToText(encoded).TrimEnd('\n').ShouldBe(Convert.ToBase64String(data));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "Zg")]
    [InlineData("fo", "Zm8")]
    [InlineData("foo", "Zm9v")]
    [InlineData("foobar", "Zm9vYmFy")]
    [InlineData("héllo ☕", "aMOpbGxvIOKYlQ")]
    [InlineData("<<???>>", "PDw_Pz8-Pg")]
    public async Task Encodes_base64url_without_padding(string text, string base64Url)
    {
        var output = new MemoryStream();

        await Base64Codec.EncodeAsync(FromText(text), output, Base64Variant.Url, Ct);

        ToText(output).ShouldBe(base64Url + "\n");
    }

    [Theory]
    [InlineData("fbff", "-_8")]
    [InlineData("fbefbe", "----")]
    [InlineData("ffffff", "____")]
    public async Task Base64url_uses_dash_and_underscore_for_the_last_two_characters(string hex, string base64Url)
    {
        var output = new MemoryStream();

        await Base64Codec.EncodeAsync(new MemoryStream(Convert.FromHexString(hex)), output, Base64Variant.Url, Ct);

        ToText(output).ShouldBe(base64Url + "\n");
    }

    [Theory]
    [InlineData("Zg", "f")]
    [InlineData("Zg==", "f")]
    [InlineData("Zm8", "fo")]
    [InlineData("Zm8=", "fo")]
    [InlineData("Zm9vYmFy", "foobar")]
    [InlineData("PDw_Pz8-Pg", "<<???>>")]
    [InlineData("PDw_Pz8-Pg==", "<<???>>")]
    [InlineData("Zm9v\r\nYmE\r\n", "fooba")]
    [InlineData("  Zg  ", "f")]
    [InlineData("", "")]
    public async Task Decodes_base64url_with_or_without_padding(string base64Url, string text)
    {
        var output = new MemoryStream();

        await Base64Codec.DecodeAsync(FromText(base64Url), output, Base64Variant.Url, Ct);

        ToText(output).ShouldBe(text);
    }

    [Theory]
    [InlineData("PDw/Pz8+Pg", "The input is not valid base64url.")]
    [InlineData("+/8=", "The input is not valid base64url.")]
    [InlineData("Zm9v!mFy", "The input is not valid base64url.")]
    [InlineData("Zg=", "The input is not valid base64url.")]
    [InlineData("Z=", "The input is not valid base64url.")]
    [InlineData("Zm8==", "The input is not valid base64url.")]
    [InlineData("Zg==Zm9v", "The input is not valid base64url.")]
    [InlineData("Zg%%", "The input is not valid base64url.")]
    [InlineData("Zm8%", "The input is not valid base64url.")]
    [InlineData("Zg%", "The input is not valid base64url.")]
    [InlineData("Zm9vZg%%Zm9v", "The input is not valid base64url.")]
    [InlineData("Zg%3D%3D", "The input is not valid base64url.")]
    [InlineData("Zh", "The input is not valid base64url.")]
    [InlineData("Z", "The base64url input is truncated: its length is one more than a multiple of 4.")]
    [InlineData("Zm9vY", "The base64url input is truncated: its length is one more than a multiple of 4.")]
    [InlineData("Zm9v\nY\n", "The base64url input is truncated: its length is one more than a multiple of 4.")]
    public async Task Decode_rejects_invalid_base64url(string base64Url, string message)
    {
        var ex = await Should.ThrowAsync<FormatException>(
            () => Base64Codec.DecodeAsync(FromText(base64Url), new MemoryStream(), Base64Variant.Url, Ct));

        ex.Message.ShouldBe(message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(48 * 1024)]
    [InlineData(48 * 1024 + 1)]
    [InlineData(48 * 1024 + 2)]
    [InlineData(3 * 1024 * 1024 + 7)]
    [InlineData(3 * 1024 * 1024 + 8)]
    public async Task Round_trips_binary_content_as_base64url_across_chunk_boundaries(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);
        var encoded = new MemoryStream();
        await Base64Codec.EncodeAsync(new MemoryStream(data), encoded, Base64Variant.Url, Ct);
        encoded.Position = 0;
        var decoded = new MemoryStream();

        await Base64Codec.DecodeAsync(encoded, decoded, Base64Variant.Url, Ct);

        decoded.ToArray().ShouldBe(data);
        ToText(encoded).ShouldBe(ToBase64Url(Convert.ToBase64String(data)) + "\n");
    }

    [Theory]
    [InlineData(Base64Variant.Standard, 1000)]
    [InlineData(Base64Variant.Standard, 1001)]
    [InlineData(Base64Variant.Url, 1000)]
    [InlineData(Base64Variant.Url, 1001)]
    public async Task Decodes_wrapped_input_that_arrives_a_few_bytes_at_a_time(Base64Variant variant, int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);
        var encoded = new MemoryStream();
        await Base64Codec.EncodeAsync(new MemoryStream(data), encoded, variant, Ct);
        var wrapped = string.Join("\r\n", ToText(encoded).TrimEnd('\n').Chunk(76).Select(line => new string(line))) + "\r\n";
        var decoded = new MemoryStream();

        await Base64Codec.DecodeAsync(new TrickleStream(Encoding.ASCII.GetBytes(wrapped), maxRead: 3), decoded, variant, Ct);

        decoded.ToArray().ShouldBe(data);
    }

    [Fact]
    public async Task Rejects_an_undefined_variant()
    {
        var variant = (Base64Variant)42;

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => Base64Codec.EncodeAsync(FromText("f"), new MemoryStream(), variant, Ct));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => Base64Codec.DecodeAsync(FromText("Zg"), new MemoryStream(), variant, Ct));
    }

    private static string ToBase64Url(string base64) => base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
