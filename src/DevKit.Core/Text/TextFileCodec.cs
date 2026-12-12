using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DevKit.Core.Text;

/// <summary>
/// Decodes file bytes to text and encodes text back to bytes in the same encoding, keeping a byte-order mark
/// only if the original had one. UTF-8, UTF-16 and UTF-32 are supported; anything else is refused rather than
/// risk corrupting it.
/// </summary>
public static class TextFileCodec
{
    private const int BinarySniffLength = 8000;

    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding s_utf8WithBom = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Tries to decode <paramref name="bytes"/> as text.</summary>
    /// <param name="bytes">The file content.</param>
    /// <param name="text">The decoded text and how to re-encode it, on success.</param>
    /// <param name="reason">Why the bytes were refused, on failure.</param>
    public static bool TryDecode(
        ReadOnlySpan<byte> bytes,
        [NotNullWhen(true)] out DecodedText? text,
        [NotNullWhen(false)] out string? reason)
    {
        var (encoding, bomLength) = DetectBom(bytes);
        if (encoding is null && bytes[..Math.Min(bytes.Length, BinarySniffLength)].Contains((byte)0))
        {
            text = null;
            reason = "binary file";
            return false;
        }

        encoding ??= s_utf8;
        try
        {
            text = new DecodedText(encoding.GetString(bytes[bomLength..]), encoding, bomLength > 0);
            reason = null;
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = null;
            reason = bomLength > 0
                ? $"invalid {encoding.WebName} content"
                : "not UTF-8, UTF-16 or UTF-32 text";
            return false;
        }
    }

    private static (Encoding? Encoding, int BomLength) DetectBom(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => (s_utf8WithBom, 3),
        [0xFF, 0xFE, 0x00, 0x00, ..] => (new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true), 4),
        [0x00, 0x00, 0xFE, 0xFF, ..] => (new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true), 4),
        [0xFF, 0xFE, ..] => (new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true), 2),
        [0xFE, 0xFF, ..] => (new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true), 2),
        _ => (null, 0),
    };
}

/// <summary>Text decoded by <see cref="TextFileCodec"/>, with what is needed to write it back unchanged.</summary>
/// <param name="Text">The decoded text, without the byte-order mark.</param>
/// <param name="Encoding">The encoding the bytes were in.</param>
/// <param name="HasBom">Whether the bytes started with a byte-order mark.</param>
public sealed record DecodedText(string Text, Encoding Encoding, bool HasBom)
{
    /// <summary>Encodes <paramref name="text"/> in the original encoding, with the BOM if the original had one.</summary>
    public byte[] Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var preamble = HasBom ? Encoding.GetPreamble() : [];
        var bytes = new byte[preamble.Length + Encoding.GetByteCount(text)];
        preamble.CopyTo(bytes, 0);
        Encoding.GetBytes(text, 0, text.Length, bytes, preamble.Length);
        return bytes;
    }
}
