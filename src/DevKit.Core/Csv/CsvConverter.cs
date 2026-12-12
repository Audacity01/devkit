using System.Buffers;
using System.Text;
using System.Text.Json;
using DevKit.Core.Json;

namespace DevKit.Core.Csv;

/// <summary>Converts between CSV and JSON and summarises CSV files.</summary>
public static class CsvConverter
{
    private static readonly byte[] s_newLine = [(byte)'\n'];

    /// <summary>
    /// Streams CSV records to a JSON array of objects keyed by the header row. Values stay strings; nothing is
    /// inferred. Empty header names become <c>column{N}</c> and duplicates get a <c>_2</c>, <c>_3</c> suffix.
    /// </summary>
    /// <exception cref="CsvFormatException">The CSV is malformed or a record has the wrong number of fields.</exception>
    public static async Task<CsvToJsonResult> CsvToJsonAsync(
        TextReader csv, Stream json, char delimiter = ',', bool indented = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csv);
        ArgumentNullException.ThrowIfNull(json);

        var reader = new CsvReader(csv, delimiter);
        long records = 0;
        IReadOnlyList<string> renamed = [];

        // Read the header before writing anything: the first read decodes the first buffer of input, so most bad
        // input (malformed quoting, text that is not UTF-8) fails here and leaves no stray "[" on the output.
        reader.TryReadRecord(out var header);
        await using (var writer = new Utf8JsonWriter(json, JsonTools.CreateWriterOptions(indented)))
        {
            writer.WriteStartArray();
            if (header is not null)
            {
                var names = MakeUniqueNames(header, out renamed);
                foreach (var record in reader.ReadRecords(cancellationToken))
                {
                    EnsureFieldCount(record, names.Length, reader.RecordLine);
                    writer.WriteStartObject();
                    for (var i = 0; i < names.Length; i++)
                    {
                        writer.WriteString(names[i], record[i]);
                    }

                    writer.WriteEndObject();
                    records++;
                    if (writer.BytesPending > 64 * 1024)
                    {
                        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            writer.WriteEndArray();
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await json.WriteAsync(s_newLine, cancellationToken).ConfigureAwait(false);
        await json.FlushAsync(cancellationToken).ConfigureAwait(false);
        return new CsvToJsonResult(records, renamed);
    }

    /// <summary>
    /// Converts a JSON array of objects to CSV. The header is the union of all property names in first-seen order;
    /// missing properties and <c>null</c> become empty fields, and nested objects or arrays are written as compact JSON.
    /// </summary>
    /// <returns>The number of data records written.</returns>
    /// <exception cref="JsonException">The input is not valid JSON or not UTF-8.</exception>
    /// <exception cref="InvalidDataException">The JSON is not an array of objects.</exception>
    public static async Task<int> JsonToCsvAsync(
        Stream json, TextWriter csv, char delimiter = ',', CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(csv);

        using var document = await JsonTools.ParseDocumentAsync(json, cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"Expected a JSON array of objects but the input is {Article(root.ValueKind)}.");
        }

        var headers = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var element in root.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"Array item {index} is {Article(element.ValueKind)}; expected an object.");
            }

            foreach (var property in element.EnumerateObject())
            {
                if (seen.Add(property.Name))
                {
                    headers.Add(property.Name);
                }
            }

            index++;
        }

        if (index == 0)
        {
            return 0;
        }

        var writer = new CsvWriter(csv, delimiter);
        writer.WriteRecord(headers);
        foreach (var element in root.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteRecord(headers.Select(h => element.TryGetProperty(h, out var value) ? ToField(value) : null));
        }

        await csv.FlushAsync(cancellationToken).ConfigureAwait(false);
        return index;
    }

    /// <summary>Counts rows and, per column, empty values and the longest value.</summary>
    /// <exception cref="CsvFormatException">The CSV is malformed or a record has the wrong number of fields.</exception>
    public static CsvStats GetStats(TextReader csv, char delimiter = ',', CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csv);

        var reader = new CsvReader(csv, delimiter);
        if (!reader.TryReadRecord(out var header))
        {
            return new CsvStats(0, []);
        }

        var empty = new long[header.Length];
        var longest = new int[header.Length];
        long rows = 0;
        foreach (var record in reader.ReadRecords(cancellationToken))
        {
            EnsureFieldCount(record, header.Length, reader.RecordLine);
            for (var i = 0; i < record.Length; i++)
            {
                if (record[i].Length == 0)
                {
                    empty[i]++;
                }

                longest[i] = Math.Max(longest[i], record[i].Length);
            }

            rows++;
        }

        var columns = header.Select((name, i) => new CsvColumnStats(name, empty[i], longest[i])).ToArray();
        return new CsvStats(rows, columns);
    }

    internal static string[] MakeUniqueNames(string[] header, out IReadOnlyList<string> renamed)
    {
        var names = new string[header.Length];
        var used = new HashSet<string>(StringComparer.Ordinal);
        var changes = new List<string>();
        for (var i = 0; i < header.Length; i++)
        {
            var original = header[i];
            var baseName = original.Length == 0 ? $"column{i + 1}" : original;
            var name = baseName;
            for (var n = 2; !used.Add(name); n++)
            {
                name = $"{baseName}_{n}";
            }

            if (!string.Equals(name, original, StringComparison.Ordinal))
            {
                changes.Add(original.Length == 0 ? $"column {i + 1} (empty) -> {name}" : $"{original} -> {name}");
            }

            names[i] = name;
        }

        renamed = changes;
        return names;
    }

    private static void EnsureFieldCount(string[] record, int expected, long line)
    {
        if (record.Length != expected)
        {
            throw new CsvFormatException(
                $"The record on line {line} has {record.Length} field(s); the header has {expected}.", line);
        }
    }

    private static string? ToField(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => value.GetRawText(),
        _ => ToCompactJson(value),
    };

    private static string ToCompactJson(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false)))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Article(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        _ => "null",
    };
}

/// <summary>The outcome of <see cref="CsvConverter.CsvToJsonAsync"/>.</summary>
/// <param name="Records">The number of data records written.</param>
/// <param name="RenamedColumns">Header names that were empty or duplicated, as "old -> new".</param>
public sealed record CsvToJsonResult(long Records, IReadOnlyList<string> RenamedColumns);

/// <summary>Summary statistics for a CSV file.</summary>
/// <param name="Rows">The number of data records (the header is not counted).</param>
/// <param name="Columns">One entry per header column.</param>
public sealed record CsvStats(long Rows, IReadOnlyList<CsvColumnStats> Columns);

/// <summary>Statistics for one CSV column.</summary>
/// <param name="Name">The header name.</param>
/// <param name="Empty">How many records have an empty value in this column.</param>
/// <param name="MaxLength">The length of the longest value, in UTF-16 code units.</param>
public sealed record CsvColumnStats(string Name, long Empty, int MaxLength);
