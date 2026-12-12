namespace DevKit.Core.Csv;

/// <summary>
/// Writes RFC 4180 records: a field is quoted only when it contains the delimiter, a quote or a line break, and
/// quotes inside it are doubled. Records end with CRLF unless another line ending is given.
/// </summary>
public sealed class CsvWriter
{
    private readonly TextWriter _writer;
    private readonly char _delimiter;
    private readonly string _newLine;
    private readonly char[] _mustQuote;

    /// <summary>Creates a writer over <paramref name="writer"/>.</summary>
    /// <exception cref="ArgumentException">The delimiter is a quote or a line-break character.</exception>
    public CsvWriter(TextWriter writer, char delimiter = ',', string newLine = "\r\n")
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentException.ThrowIfNullOrEmpty(newLine);
        CsvReader.ValidateDelimiter(delimiter);
        _writer = writer;
        _delimiter = delimiter;
        _newLine = newLine;
        _mustQuote = [delimiter, '"', '\r', '\n'];
    }

    /// <summary>Writes one record. A <see langword="null"/> field is written as an empty field.</summary>
    public void WriteRecord(IEnumerable<string?> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        var first = true;
        foreach (var field in fields)
        {
            if (!first)
            {
                _writer.Write(_delimiter);
            }

            WriteField(field);
            first = false;
        }

        _writer.Write(_newLine);
    }

    private void WriteField(string? field)
    {
        if (string.IsNullOrEmpty(field))
        {
            return;
        }

        if (field.AsSpan().IndexOfAny(_mustQuote) < 0)
        {
            _writer.Write(field);
            return;
        }

        _writer.Write('"');
        _writer.Write(field.Replace("\"", "\"\"", StringComparison.Ordinal));
        _writer.Write('"');
    }
}
