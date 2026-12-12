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
}
