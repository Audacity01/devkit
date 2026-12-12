using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DevKit.Core.Csv;

/// <summary>
/// Reads RFC 4180 records from a <see cref="TextReader"/>: quoted fields may contain the delimiter, line breaks and
/// escaped quotes (<c>""</c>); fields are never trimmed; LF, CRLF and CR line endings are accepted. Empty lines
/// between records are skipped.
/// </summary>
public sealed class CsvReader
{
    private const int Eof = -1;

    private readonly TextReader _reader;
    private readonly char _delimiter;
    private readonly char[] _buffer = new char[16 * 1024];
    private readonly StringBuilder _field = new();
    private int _position;
    private int _length;
    private long _line = 1;

    /// <summary>Creates a reader over <paramref name="reader"/>.</summary>
    /// <param name="reader">The text to parse.</param>
    /// <param name="delimiter">The field separator; a comma unless stated otherwise.</param>
    /// <exception cref="ArgumentException">The delimiter is a quote or a line-break character.</exception>
    public CsvReader(TextReader reader, char delimiter = ',')
    {
        ArgumentNullException.ThrowIfNull(reader);
        ValidateDelimiter(delimiter);
        _reader = reader;
        _delimiter = delimiter;
    }

    /// <summary>Gets the 1-based line on which the most recently read record starts.</summary>
    public long RecordLine { get; private set; }

    /// <summary>Reads every remaining record.</summary>
    public IEnumerable<string[]> ReadRecords(CancellationToken cancellationToken = default)
    {
        while (TryReadRecord(out var record))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return record;
        }
    }

    /// <summary>Reads the next record.</summary>
    /// <returns><see langword="false"/> at the end of the input.</returns>
    /// <exception cref="CsvFormatException">A quoted field is malformed or never closed.</exception>
    public bool TryReadRecord([NotNullWhen(true)] out string[]? record)
    {
        // Skip blank lines (including the newline that usually ends the file).
        while (Peek() is '\r' or '\n')
        {
            ConsumeLineBreak();
        }

        if (Peek() == Eof)
        {
            record = null;
            return false;
        }

        RecordLine = _line;
        var fields = new List<string>();
        while (true)
        {
            var endOfRecord = Peek() == '"' ? ReadQuotedField() : ReadUnquotedField();
            fields.Add(_field.ToString());
            _field.Clear();

            if (endOfRecord)
            {
                ConsumeLineBreak();
                record = [.. fields];
                return true;
            }
        }
    }

    internal static void ValidateDelimiter(char delimiter)
    {
        if (delimiter is '"' or '\r' or '\n')
        {
            throw new ArgumentException("The delimiter cannot be a quote or a line break.", nameof(delimiter));
        }
    }

    // Each Read*Field method leaves the delimiter consumed and returns false, or stops before the
    // line break / end of input and returns true.
    private bool ReadUnquotedField()
    {
        while (true)
        {
            var c = Peek();
            if (c == _delimiter)
            {
                Read();
                return false;
            }

            if (c is Eof or '\r' or '\n')
            {
                return true;
            }

            _field.Append((char)Read());
        }
    }

    private bool ReadQuotedField()
    {
        var startLine = _line;
        Read(); // opening quote
        while (true)
        {
            var c = Read();
            switch (c)
            {
                case Eof:
                    throw new CsvFormatException($"Quoted field starting on line {startLine} is never closed.", startLine);
                case '"' when Peek() == '"':
                    Read();
                    _field.Append('"');
                    break;
                case '"':
                    var next = Peek();
                    if (next == _delimiter)
                    {
                        Read();
                        return false;
                    }

                    if (next is Eof or '\r' or '\n')
                    {
                        return true;
                    }

                    throw new CsvFormatException(
                        $"Unexpected character '{(char)next}' after a closing quote on line {_line}.", _line);
                case '\n':
                    _line++;
                    _field.Append('\n');
                    break;
                case '\r':
                    if (Peek() != '\n')
                    {
                        _line++;
                    }

                    _field.Append('\r');
                    break;
                default:
                    _field.Append((char)c);
                    break;
            }
        }
    }

    private void ConsumeLineBreak()
    {
        switch (Peek())
        {
            case '\r':
                Read();
                if (Peek() == '\n')
                {
                    Read();
                }

                _line++;
                break;
            case '\n':
                Read();
                _line++;
                break;
            default:
                break;
        }
    }

    private int Peek()
    {
        if (_position < _length)
        {
            return _buffer[_position];
        }

        _length = _reader.Read(_buffer, 0, _buffer.Length);
        _position = 0;
        return _length == 0 ? Eof : _buffer[0];
    }

    private int Read()
    {
        var c = Peek();
        if (c != Eof)
        {
            _position++;
        }

        return c;
    }
}
