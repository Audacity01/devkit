using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace DevKit.Core.Json;

/// <summary>Reads JSON text as bytes and turns it into the UTF-8 that <see cref="JsonDocument"/> parses.</summary>
internal static class JsonText
{
    private static readonly byte[] s_utf8Bom = [0xEF, 0xBB, 0xBF];

    // U+2028 and U+2029 in UTF-8.
    private static ReadOnlySpan<byte> LineSeparator => [0xE2, 0x80, 0xA8];

    private static ReadOnlySpan<byte> ParagraphSeparator => [0xE2, 0x80, 0xA9];

    /// <summary>
    /// Reads all of <paramref name="input"/> and returns it as UTF-8 without a byte-order mark. JSON text must be
    /// UTF-8 (RFC 8259), and <see cref="JsonDocument"/> does not check the bytes inside strings: without this check,
    /// input such as Windows-1252 text would pass validation and be written back with U+FFFD replacement characters.
    /// A UTF-8 byte-order mark is skipped. <see cref="JsonSyntax.Jsonc"/> also reads UTF-16 and UTF-32 that start with
    /// a byte-order mark, as .NET does when it reads a configuration file.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid text in an encoding <paramref name="syntax"/> allows.</exception>
    public static async Task<ReadOnlyMemory<byte>> ReadAsync(Stream input, JsonSyntax syntax, CancellationToken cancellationToken)
    {
        // JsonDocument holds the whole document in memory anyway. Disposing a MemoryStream does not release its
        // array (it owns no unmanaged resources), so the caller can keep using it.
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return ToUtf8(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), syntax);
    }

    /// <summary>Returns <paramref name="bytes"/> as UTF-8 without a byte-order mark; see <see cref="ReadAsync"/>.</summary>
    /// <exception cref="JsonException">The input is not valid text in an encoding <paramref name="syntax"/> allows.</exception>
    public static ReadOnlyMemory<byte> ToUtf8(ReadOnlyMemory<byte> bytes, JsonSyntax syntax)
    {
        if (syntax == JsonSyntax.Jsonc && DetectUnicodeBom(bytes.Span) is { } bom)
        {
            return Transcode(bytes.Span[bom.Length..], bom);
        }

        if (bytes.Span.StartsWith(s_utf8Bom))
        {
            bytes = bytes[s_utf8Bom.Length..];
        }

        if (!Utf8.IsValid(bytes.Span))
        {
            throw InvalidUtf8(bytes.Span, syntax);
        }

        return bytes;
    }

    /// <summary>
    /// Gets whether <paramref name="json"/> holds no value at all: only whitespace and, for
    /// <see cref="JsonSyntax.Jsonc"/>, comments. The parser's own message for that case talks about "isFinalBlock".
    /// </summary>
    /// <param name="json">The UTF-8 text.</param>
    /// <param name="syntax">Whether comments count as blank.</param>
    /// <param name="hasComments">Set when the text holds comments.</param>
    public static bool IsBlank(ReadOnlySpan<byte> json, JsonSyntax syntax, out bool hasComments)
    {
        hasComments = false;
        var i = 0;
        while (i < json.Length)
        {
            var b = json[i];
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                i++;
                continue;
            }

            if (syntax != JsonSyntax.Jsonc || b != '/' || i + 1 == json.Length)
            {
                return false;
            }

            var rest = json[(i + 2)..];
            int length;
            if (json[i + 1] == '/')
            {
                length = rest.IndexOfAny((byte)'\n', (byte)'\r');
                length = length < 0 ? rest.Length : length;

                // The parser rejects a line or paragraph separator in a line comment; leave that error to it.
                if (rest[..length].IndexOf(LineSeparator) >= 0 || rest[..length].IndexOf(ParagraphSeparator) >= 0)
                {
                    return false;
                }
            }
            else if (json[i + 1] == '*')
            {
                length = rest.IndexOf("*/"u8);
                if (length < 0)
                {
                    return false; // unterminated: the parser says so
                }

                length += 2;
            }
            else
            {
                return false;
            }

            hasComments = true;
            i += 2 + length;
        }

        return true;
    }

    /// <summary>The byte-order marks that select another encoding, in the order <see cref="StreamReader"/> checks them.</summary>
    private static Bom? DetectUnicodeBom(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 2)
        {
            return null;
        }

        if (bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return new Bom("UTF-16", 2, CodeUnit: 2, BigEndian: true);
        }

        if (bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            // FF FE 00 00 is UTF-32 little-endian; StreamReader decides the same way.
            return bytes.Length >= 4 && bytes[2] == 0 && bytes[3] == 0
                ? new Bom("UTF-32", 4, CodeUnit: 4, BigEndian: false)
                : new Bom("UTF-16", 2, CodeUnit: 2, BigEndian: false);
        }

        return bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF
            ? new Bom("UTF-32", 4, CodeUnit: 4, BigEndian: true)
            : null;
    }

    private static ReadOnlyMemory<byte> Transcode(ReadOnlySpan<byte> bytes, Bom bom)
    {
        var encoding = bom.CodeUnit == 2
            ? (Encoding)new UnicodeEncoding(bom.BigEndian, byteOrderMark: false, throwOnInvalidBytes: true)
            : new UTF32Encoding(bom.BigEndian, byteOrderMark: false, throwOnInvalidCharacters: true);
        var invalid = bom.CodeUnit == 2 ? FindInvalidUtf16(bytes, bom.BigEndian) : FindInvalidUtf32(bytes, bom.BigEndian);
        if (invalid < 0)
        {
            return Encoding.UTF8.GetBytes(encoding.GetString(bytes));
        }

        // Report the position in the UTF-8 text the parser would have seen, as for every other error.
        var valid = Encoding.UTF8.GetBytes(encoding.GetString(bytes[..invalid]));
        var (line, position) = new JsonLineMap(valid).Locate(valid.Length);
        return Throw(
            $"The input is not valid {bom.Name}, which its byte-order mark announces; JSONC text must be valid Unicode.",
            line,
            position);
    }

    private static int FindInvalidUtf16(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        var i = 0;
        for (; i + 1 < bytes.Length; i += 2)
        {
            var unit = (char)(bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes[i..]) : BinaryPrimitives.ReadUInt16LittleEndian(bytes[i..]));
            if (char.IsHighSurrogate(unit))
            {
                if (i + 3 < bytes.Length)
                {
                    var next = (char)(bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 2)..]) : BinaryPrimitives.ReadUInt16LittleEndian(bytes[(i + 2)..]));
                    if (char.IsLowSurrogate(next))
                    {
                        i += 2;
                        continue;
                    }
                }

                return i;
            }

            if (char.IsLowSurrogate(unit))
            {
                return i;
            }
        }

        return i < bytes.Length ? i : -1; // an odd byte at the end
    }

    private static int FindInvalidUtf32(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        var i = 0;
        for (; i + 3 < bytes.Length; i += 4)
        {
            var value = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]) : BinaryPrimitives.ReadUInt32LittleEndian(bytes[i..]);
            if (!Rune.IsValid(value))
            {
                return i;
            }
        }

        return i < bytes.Length ? i : -1; // 1 to 3 bytes at the end
    }

    private static JsonException InvalidUtf8(ReadOnlySpan<byte> json, JsonSyntax syntax)
    {
        var offset = 0;
        while (Rune.DecodeFromUtf8(json[offset..], out _, out var consumed) == OperationStatus.Done)
        {
            offset += consumed;
        }

        var (line, position) = new JsonLineMap(json).Locate(offset);
        var rule = syntax == JsonSyntax.Jsonc
            ? "JSONC text must be UTF-8, or UTF-16 or UTF-32 with a byte-order mark"
            : "JSON text must be UTF-8";
        return new JsonException($"The input is not UTF-8 (byte 0x{json[offset]:X2}); {rule}.", path: null, line, position);
    }

    private static ReadOnlyMemory<byte> Throw(string message, long line, long position) =>
        throw new JsonException(message, path: null, line, position);

    private sealed record Bom(string Name, int Length, int CodeUnit, bool BigEndian);
}

/// <summary>
/// Turns byte offsets in UTF-8 JSON text into the 0-based line and byte position in that line, counted as the parser
/// counts them in <see cref="JsonException"/>: a line ends at <c>\n</c>, and positions are bytes, not characters.
/// </summary>
internal sealed class JsonLineMap
{
    private readonly List<int> _lineStarts = [0];

    public JsonLineMap(ReadOnlySpan<byte> json)
    {
        var offset = 0;
        int next;
        while ((next = json[offset..].IndexOf((byte)'\n')) >= 0)
        {
            offset += next + 1;
            _lineStarts.Add(offset);
        }
    }

    /// <summary>Gets the 0-based line and byte position in that line of <paramref name="offset"/>.</summary>
    public (long Line, long Position) Locate(long offset)
    {
        var index = _lineStarts.BinarySearch((int)offset);
        var line = index >= 0 ? index : ~index - 1;
        return (line, offset - _lineStarts[line]);
    }

    /// <summary>
    /// Converts a 1-based line and byte position, as the parser reports them, to the 1-based column in characters
    /// (UTF-16 code units, as editors and CI annotations count them) in <paramref name="json"/>, the text this map was
    /// made from. A line that the text does not have keeps the byte position, and a position past the end of the text
    /// counts to the end.
    /// </summary>
    public long Column(ReadOnlySpan<byte> json, long line, long position)
    {
        if (line < 1 || line > _lineStarts.Count || position < 1)
        {
            return position;
        }

        var start = _lineStarts[(int)(line - 1)];
        var length = (int)Math.Min(position - 1, json.Length - start);
        return Encoding.UTF8.GetCharCount(json.Slice(start, length)) + 1;
    }
}
