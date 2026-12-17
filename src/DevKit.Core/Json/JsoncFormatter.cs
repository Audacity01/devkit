using System.Buffers;
using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>
/// Pretty-prints JSONC and keeps its comments. For a document without comments the output is, byte for byte, what
/// <see cref="Utf8JsonWriter"/> writes with <see cref="JsonTools.CreateWriterOptions"/>, so a JSONC file and the same
/// file read as JSON format alike.
/// </summary>
/// <remarks>
/// <para>
/// A comment that shares a line with the token before it stays at the end of that line, after the comma if one
/// follows; any other comment gets a line of its own, indented like the items around it. Comments keep their style
/// (<c>//</c> or <c>/* */</c>) and text, except that trailing spaces are removed from line comments and line breaks
/// in block comments become <c>\n</c>. When a block comment on its own line moves to another column, its later lines
/// move by the same amount, so the comment keeps its shape. Trailing commas are dropped.
/// </para>
/// <para>
/// The input must already have been parsed as JSONC (<see cref="JsonTools.ParseDocument"/>), so it is known to be
/// valid.
/// </para>
/// </remarks>
internal sealed class JsoncFormatter
{
    private static readonly JsonReaderOptions s_readerOptions = new()
    {
        CommentHandling = JsonCommentHandling.Allow,
        AllowTrailingCommas = true,
    };

    private readonly ArrayBufferWriter<byte> _output;
    private readonly int _indentSize;
    private readonly ArrayBufferWriter<byte> _scratch;
    private readonly Utf8JsonWriter _scratchWriter;
    private readonly List<Container> _containers = [];
    private readonly List<Comment> _pending = [];
    private int _previousEnd;
    private bool _started;
    private bool _afterPropertyName;
    private bool _lineEndsInLineComment;

    private JsoncFormatter(ArrayBufferWriter<byte> output, int indentSize, ArrayBufferWriter<byte> scratch, Utf8JsonWriter scratchWriter)
    {
        _output = output;
        _indentSize = indentSize;
        _scratch = scratch;
        _scratchWriter = scratchWriter;
    }

    /// <summary>Writes <paramref name="json"/> (UTF-8 JSONC) to <paramref name="output"/>, indented and with its comments.</summary>
    /// <exception cref="FormatException">A string has an unpaired surrogate escape such as <c>\uD800</c>.</exception>
    public static void WriteIndented(ReadOnlySpan<byte> json, ArrayBufferWriter<byte> output, int indentSize)
    {
        // Strings and property names go through a Utf8JsonWriter, so they are escaped exactly as JsonDocument writes them.
        var scratch = new ArrayBufferWriter<byte>(256);
        using var scratchWriter = new Utf8JsonWriter(scratch, JsonTools.CreateWriterOptions(indented: false));
        new JsoncFormatter(output, indentSize, scratch, scratchWriter).Write(json);
    }

    private void Write(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, s_readerOptions);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.Comment)
            {
                AddComment(ref reader, json);
            }
            else
            {
                WriteToken(ref reader);
            }
        }

        // Comments after the root value.
        WritePendingComments();
    }

    private void AddComment(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        var start = (int)reader.TokenStartIndex;
        var isLine = json[start + 1] == '/';
        var text = reader.ValueSpan; // without the // or /* */
        // Only the gap since the previous token or comment is searched, so a long line with many comments is not
        // scanned again for each one. A comment on a line of its own has a line break in the gap (or is the first thing
        // in the input), so its indentation is in the gap; a comment that shares a line is never re-indented.
        var gap = json[_previousEnd..start];
        var lineBreak = gap.LastIndexOfAny((byte)'\n', (byte)'\r');
        var sameLine = _started && lineBreak < 0;
        var indentation = sameLine ? [] : gap[(lineBreak + 1)..].ToArray();
        _pending.Add(new Comment(text.ToArray(), isLine, sameLine, indentation));

        _previousEnd = start + 2 + text.Length + (isLine ? 0 : 2);
        _started = true;
    }

    private void WriteToken(ref Utf8JsonReader reader)
    {
        var type = reader.TokenType;
        var container = _containers.Count > 0 ? _containers[^1] : null;
        var isEnd = type is JsonTokenType.EndObject or JsonTokenType.EndArray;

        // A property name, or a value in an array, starts a new item; the comma goes after the previous one, ahead of
        // any comment that came between them.
        if (!isEnd && !_afterPropertyName && container is { HasItems: true })
        {
            WriteByte((byte)',');
        }

        WritePendingComments();

        if (isEnd)
        {
            _containers.RemoveAt(_containers.Count - 1);
            if (container!.HasContent)
            {
                NewLine(_containers.Count);
            }

            WriteByte(type == JsonTokenType.EndObject ? (byte)'}' : (byte)']');
        }
        else
        {
            if (_afterPropertyName)
            {
                // The value goes after "name": on the same line, unless a line comment ends that line.
                if (_lineEndsInLineComment)
                {
                    NewLine(_containers.Count);
                }
                else
                {
                    WriteByte((byte)' ');
                }

                _afterPropertyName = false;
            }
            else if (container is not null)
            {
                NewLine(_containers.Count);
                container.HasItems = true;
                container.HasContent = true;
            }
            else if (_output.WrittenCount > 0)
            {
                NewLine(0); // the root value, after comments
            }

            WriteValueOrName(ref reader, type);
        }

        _lineEndsInLineComment = false;
        _previousEnd = (int)reader.BytesConsumed;
        _started = true;
    }

    private void WriteValueOrName(ref Utf8JsonReader reader, JsonTokenType type)
    {
        switch (type)
        {
            case JsonTokenType.PropertyName:
                WriteString(ref reader);
                WriteByte((byte)':');
                _afterPropertyName = true;
                break;
            case JsonTokenType.String:
                WriteString(ref reader);
                break;
            case JsonTokenType.Number:
                WriteBytes(reader.ValueSpan); // as written, like JsonDocument
                break;
            case JsonTokenType.True:
                WriteBytes("true"u8);
                break;
            case JsonTokenType.False:
                WriteBytes("false"u8);
                break;
            case JsonTokenType.Null:
                WriteBytes("null"u8);
                break;
            case JsonTokenType.StartObject:
                WriteByte((byte)'{');
                _containers.Add(new Container());
                break;
            default: // StartArray; the reader returns no other token types here
                WriteByte((byte)'[');
                _containers.Add(new Container());
                break;
        }
    }

    private void WriteString(ref Utf8JsonReader reader)
    {
        var value = reader.ValueSpan;
        byte[]? rented = null;
        try
        {
            if (reader.ValueIsEscaped)
            {
                // Unescaped text is never longer than escaped text.
                rented = ArrayPool<byte>.Shared.Rent(value.Length);
                value = rented.AsSpan(0, CopyString(ref reader, rented));
            }

            _scratch.ResetWrittenCount();
            _scratchWriter.Reset();
            _scratchWriter.WriteStringValue(value);
            _scratchWriter.Flush();
            WriteBytes(_scratch.WrittenSpan);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static int CopyString(ref Utf8JsonReader reader, byte[] destination)
    {
        try
        {
            return reader.CopyString(destination);
        }
        catch (InvalidOperationException ex)
        {
            // The parser accepts an escaped lone surrogate such as "\uD800" but cannot turn it into text.
            throw new FormatException(JsonTools.UnpairedSurrogateMessage, ex);
        }
    }

    private void WritePendingComments()
    {
        foreach (var comment in _pending)
        {
            if (comment.SameLine && !_lineEndsInLineComment && _output.WrittenCount > 0)
            {
                WriteByte((byte)' ');
                WriteComment(comment, indentation: null);
            }
            else
            {
                NewLine(_containers.Count);
                WriteComment(comment, indentation: _containers.Count * _indentSize);
            }

            _lineEndsInLineComment = comment.IsLine;
            if (_containers.Count > 0)
            {
                _containers[^1].HasContent = true;
            }
        }

        _pending.Clear();
    }

    /// <summary>Writes a comment; <paramref name="indentation"/> is set when it starts its own line there.</summary>
    private void WriteComment(Comment comment, int? indentation)
    {
        if (comment.IsLine)
        {
            WriteBytes("//"u8);
            WriteBytes(comment.Text.AsSpan().TrimEnd(" \t"u8));
            return;
        }

        WriteBytes("/*"u8);
        ReadOnlySpan<byte> text = comment.Text;
        var first = true;
        while (true)
        {
            var end = text.IndexOfAny((byte)'\r', (byte)'\n');
            var line = end < 0 ? text : text[..end];
            if (!first)
            {
                WriteByte((byte)'\n');
                if (indentation is { } to)
                {
                    line = Reindent(line, comment.Indentation, to, isLast: end < 0);
                }
            }

            WriteBytes(line);
            if (end < 0)
            {
                break;
            }

            // \r\n and a lone \r both become \n.
            text = text[(end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1))..];
            first = false;
        }

        WriteBytes("*/"u8);
    }

    /// <summary>
    /// Writes the indentation of a later line of a block comment that moved from <paramref name="from"/> (the blanks
    /// before the comment on its line in the input) to <paramref name="to"/> spaces, and returns the rest of the line,
    /// so that the comment keeps its shape. With spaces only, the line moves by as many columns as the comment did,
    /// but not past the left margin; a line that starts with the comment's own blanks, tabs included, gets the new
    /// indentation in their place; any other line is kept as written. A blank line is kept too, except the last,
    /// where the closing <c>*/</c> goes.
    /// </summary>
    private ReadOnlySpan<byte> Reindent(ReadOnlySpan<byte> line, ReadOnlySpan<byte> from, int to, bool isLast)
    {
        var lead = line.Length - line.TrimStart(" \t"u8).Length;
        if (lead == line.Length && !isLast)
        {
            return line;
        }

        if (line[..lead].IndexOfAnyExcept((byte)' ') < 0 && from.IndexOfAnyExcept((byte)' ') < 0)
        {
            WriteSpaces(Math.Max(0, lead + to - from.Length));
            return line[lead..];
        }

        if (line.StartsWith(from))
        {
            WriteSpaces(to);
            return line[from.Length..];
        }

        return line;
    }

    private void NewLine(int depth)
    {
        if (_output.WrittenCount > 0)
        {
            WriteByte((byte)'\n');
        }

        WriteSpaces(depth * _indentSize);
    }

    private void WriteSpaces(int count)
    {
        _output.GetSpan(count)[..count].Fill((byte)' ');
        _output.Advance(count);
    }

    private void WriteByte(byte value)
    {
        _output.GetSpan(1)[0] = value;
        _output.Advance(1);
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_output.GetSpan(bytes.Length));
        _output.Advance(bytes.Length);
    }

    /// <summary>An open object or array: whether it has an item yet, and whether anything (an item or a comment) is in it.</summary>
    private sealed class Container
    {
        public bool HasItems { get; set; }

        public bool HasContent { get; set; }
    }

    /// <param name="Text">The comment without its delimiters.</param>
    /// <param name="IsLine">Whether it is a <c>//</c> comment rather than a <c>/* */</c> one.</param>
    /// <param name="SameLine">Whether it starts on the line where the previous token or comment ends.</param>
    /// <param name="Indentation">For a comment on a line of its own, what comes before it on that line in the input: usually blanks.</param>
    private sealed record Comment(byte[] Text, bool IsLine, bool SameLine, byte[] Indentation);
}
