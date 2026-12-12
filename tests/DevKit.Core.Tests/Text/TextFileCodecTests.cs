using System.Text;
using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class TextFileCodecTests
{
    public static TheoryData<string, byte[]> EncodedSamples
    {
        get
        {
            const string sample = "héllo\r\nwörld ☕";
            return new TheoryData<string, byte[]>
            {
                { "utf-8 without BOM", Encoding.UTF8.GetBytes(sample) },
                { "utf-8 with BOM", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sample)] },
                { "utf-16 LE", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(sample)] },
                { "utf-16 BE", [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(sample)] },
                { "utf-32 LE", [.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(sample)] },
                { "utf-32 BE", [.. new UTF32Encoding(true, true).GetPreamble(), .. new UTF32Encoding(true, true).GetBytes(sample)] },
            };
        }
    }

    [Theory]
    [MemberData(nameof(EncodedSamples))]
    public void Decodes_and_re_encodes_byte_for_byte(string label, byte[] bytes)
    {
        TextFileCodec.TryDecode(bytes, out var decoded, out var reason).ShouldBeTrue(label);

        reason.ShouldBeNull();
        decoded.Text.ShouldBe("héllo\r\nwörld ☕");
        decoded.Encode(decoded.Text).ShouldBe(bytes, label);
    }

    [Fact]
    public void Keeps_the_bom_when_the_text_changes()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. "old"u8.ToArray()];
        TextFileCodec.TryDecode(bytes, out var decoded, out _).ShouldBeTrue();

        decoded.HasBom.ShouldBeTrue();
        decoded.Encode("new").ShouldBe([0xEF, 0xBB, 0xBF, .. "new"u8.ToArray()]);
    }

    [Fact]
    public void Does_not_add_a_bom_that_was_not_there()
    {
        TextFileCodec.TryDecode("plain"u8, out var decoded, out _).ShouldBeTrue();

        decoded.HasBom.ShouldBeFalse();
        decoded.Encode("é").ShouldBe([0xC3, 0xA9]);
    }

    [Fact]
    public void Refuses_binary_content()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

        TextFileCodec.TryDecode(png, out var decoded, out var reason).ShouldBeFalse();

        decoded.ShouldBeNull();
        reason.ShouldBe("binary file");
    }

    [Fact]
    public void Refuses_legacy_encodings_instead_of_corrupting_them()
    {
        byte[] latin1 = [(byte)'c', (byte)'a', (byte)'f', 0xE9];

        TextFileCodec.TryDecode(latin1, out _, out var reason).ShouldBeFalse();

        reason.ShouldBe("not UTF-8, UTF-16 or UTF-32 text");
    }

    [Fact]
    public void Refuses_invalid_bytes_after_a_bom()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, 0xFF, 0xFE, 0xFD];

        TextFileCodec.TryDecode(bytes, out _, out var reason).ShouldBeFalse();

        reason.ShouldBe("invalid utf-8 content");
    }

    [Fact]
    public void Empty_files_are_empty_utf8_text()
    {
        TextFileCodec.TryDecode([], out var decoded, out _).ShouldBeTrue();

        decoded.Text.ShouldBeEmpty();
        decoded.Encode(string.Empty).ShouldBeEmpty();
    }
}
