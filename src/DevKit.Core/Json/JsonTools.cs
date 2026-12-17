using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>Options for <see cref="JsonTools.FormatAsync"/>.</summary>
public sealed record JsonFormatOptions
{
    /// <summary>Options that pretty-print with two-space indentation.</summary>
    public static JsonFormatOptions Pretty { get; } = new();

    /// <summary>Options that write the smallest equivalent document.</summary>
    public static JsonFormatOptions Minified { get; } = new() { Indented = false };

    /// <summary>Gets a value indicating whether the output is indented.</summary>
    public bool Indented { get; init; } = true;

    /// <summary>Gets the number of spaces per indentation level (0 to 16).</summary>
    public int IndentSize { get; init; } = 2;

    /// <summary>
    /// Gets the dialect of the input. With <see cref="JsonSyntax.Jsonc"/>, indented output keeps the comments
    /// (minified output drops them), and trailing commas are removed either way.
    /// </summary>
    public JsonSyntax Syntax { get; init; }
}

/// <summary>Options for <see cref="JsonTools.QueryAsync"/>.</summary>
public sealed record JsonQueryOptions
{
    /// <summary>
    /// Gets a value indicating whether string values are written as plain text, without quotes or escapes, instead
    /// of as JSON. Other values are written as JSON either way.
    /// </summary>
    public bool Raw { get; init; }

    /// <summary>Gets a value indicating whether to stop after the first match.</summary>
    public bool FirstOnly { get; init; }

    /// <summary>Gets the dialect of the input.</summary>
    public JsonSyntax Syntax { get; init; }
}

/// <summary>Formats, minifies, validates and queries JSON documents.</summary>
public static class JsonTools
{
    /// <summary>The largest indentation <see cref="JsonFormatOptions.IndentSize"/> accepts.</summary>
    public const int MaxIndentSize = 16;

    // Query output is collected in a buffer of about this size before it is written, so that many small matches
    // become a few large writes.
    private const int QueryBufferSize = 64 * 1024;

    internal const string UnpairedSurrogateMessage =
        "A string has an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.";

    private static readonly byte[] s_newLine = [(byte)'\n'];

    private static readonly JsonDocumentOptions s_documentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>
    /// Reads one JSON document from <paramref name="input"/> and writes it to <paramref name="output"/>,
    /// indented or minified, followed by a newline. Non-ASCII characters are written as-is rather than
    /// re-escaped as <c>\uXXXX</c>. Nothing is written unless the whole document can be.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON (or JSONC) or not in a valid encoding.</exception>
    /// <exception cref="FormatException">
    /// A string or property name has an unpaired surrogate escape such as <c>\uD800</c>, which cannot be written as
    /// UTF-8 text.
    /// </exception>
    public static async Task FormatAsync(
        Stream input, Stream output, JsonFormatOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        CheckOptions(options);

        var json = await JsonText.ReadAsync(input, options.Syntax, cancellationToken).ConfigureAwait(false);
        var buffer = Format(json, options);
        await output.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks, without writing anything, whether <paramref name="input"/> is already exactly what
    /// <see cref="FormatAsync"/> would write for it with the same <paramref name="options"/>. The text is compared, not
    /// the bytes: a UTF-8 byte-order mark, the encoding of JSONC input (UTF-16 or UTF-32 with a byte-order mark) and
    /// whether lines end with CRLF or LF do not count, so a Windows checkout with <c>core.autocrlf</c> gets the same
    /// answer as a Linux one.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON (or JSONC) or not in a valid encoding.</exception>
    /// <exception cref="FormatException">
    /// A string or property name has an unpaired surrogate escape such as <c>\uD800</c>, which cannot be written as
    /// UTF-8 text.
    /// </exception>
    public static async Task<JsonFormatCheckResult> CheckFormatAsync(
        Stream input, JsonFormatOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckOptions(options);

        var json = await JsonText.ReadAsync(input, options.Syntax, cancellationToken).ConfigureAwait(false);
        var formatted = Format(json, options);
        return new JsonFormatCheckResult(FirstDifferentLine(json.Span, formatted.WrittenSpan));
    }

    private static void CheckOptions(JsonFormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.IndentSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.IndentSize, MaxIndentSize);
    }

    /// <summary>Formats UTF-8 text without a byte-order mark as <see cref="FormatAsync"/> writes it, final newline included.</summary>
    private static ArrayBufferWriter<byte> Format(ReadOnlyMemory<byte> json, JsonFormatOptions options)
    {
        // Parsing first gives every command the same errors, whichever way the document is then written.
        using var document = ParseDocument(json, options.Syntax);
        var buffer = new ArrayBufferWriter<byte>(json.Length + 64);
        if (options.Syntax == JsonSyntax.Jsonc && options.Indented)
        {
            JsoncFormatter.WriteIndented(json.Span, buffer, options.IndentSize);
        }
        else
        {
            using var writer = new Utf8JsonWriter(buffer, CreateWriterOptions(options.Indented, options.IndentSize));
            try
            {
                document.WriteTo(writer);
            }
            catch (InvalidOperationException ex)
            {
                // JsonDocument accepts an escaped lone surrogate such as "\uD800" but cannot turn it into text.
                throw new FormatException(UnpairedSurrogateMessage, ex);
            }
        }

        buffer.Write(s_newLine);
        return buffer;
    }

    /// <summary>
    /// Gets the 1-based number of the first line that differs between two texts, or <see langword="null"/> when they are
    /// the same apart from CRLF and LF line endings. A missing or extra final line break counts as a difference on the
    /// last line the texts share.
    /// </summary>
    internal static long? FirstDifferentLine(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected)
    {
        for (long line = 1; ; line++)
        {
            var actualEnd = actual.IndexOf((byte)'\n');
            var expectedEnd = expected.IndexOf((byte)'\n');
            var actualLine = TrimCarriageReturn(actualEnd < 0 ? actual : actual[..actualEnd]);
            var expectedLine = TrimCarriageReturn(expectedEnd < 0 ? expected : expected[..expectedEnd]);
            if (!actualLine.SequenceEqual(expectedLine) || (actualEnd < 0) != (expectedEnd < 0))
            {
                return line;
            }

            if (actualEnd < 0)
            {
                return null;
            }

            actual = actual[(actualEnd + 1)..];
            expected = expected[(expectedEnd + 1)..];
        }

        static ReadOnlySpan<byte> TrimCarriageReturn(ReadOnlySpan<byte> line) => line.EndsWith((byte)'\r') ? line[..^1] : line;
    }

    /// <summary>
    /// Reads one JSON document from <paramref name="input"/> and writes each value that <paramref name="path"/>
    /// selects to <paramref name="output"/>, in document order, each followed by a newline: as compact JSON or, with
    /// <see cref="JsonQueryOptions.Raw"/>, strings as plain text. The whole document is held in memory; the matches
    /// are written as they are found, and <see cref="JsonQueryOptions.FirstOnly"/> stops the search at the first.
    /// </summary>
    /// <returns>The number of values written; 0 when the path selects nothing.</returns>
    /// <exception cref="JsonException">The input is not valid JSON (or JSONC) or not in a valid encoding.</exception>
    /// <exception cref="FormatException">
    /// A selected value holds a string with an unpaired surrogate escape such as <c>\uD800</c>, which cannot be written
    /// as UTF-8 text.
    /// </exception>
    public static async Task<int> QueryAsync(
        Stream input, Stream output, JsonPath path, JsonQueryOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        using var document = await ParseDocumentAsync(input, options.Syntax, cancellationToken).ConfigureAwait(false);

        var buffer = new ArrayBufferWriter<byte>(QueryBufferSize);
        var count = 0;
        using (var writer = new Utf8JsonWriter(buffer, CreateWriterOptions(indented: false)))
        {
            foreach (var match in path.Select(document.RootElement, cancellationToken))
            {
                WriteMatch(match, writer, buffer, options.Raw);
                buffer.Write(s_newLine);
                count++;
                if (options.FirstOnly)
                {
                    break;
                }

                if (buffer.WrittenCount >= QueryBufferSize)
                {
                    await output.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
                    buffer.ResetWrittenCount();
                }
            }
        }

        await output.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    private static void WriteMatch(JsonElement match, Utf8JsonWriter writer, ArrayBufferWriter<byte> buffer, bool raw)
    {
        try
        {
            if (raw && match.ValueKind == JsonValueKind.String)
            {
                Encoding.UTF8.GetBytes(match.GetString(), buffer);
            }
            else
            {
                // Reset lets the writer start another top-level value after this one.
                match.WriteTo(writer);
                writer.Flush();
                writer.Reset();
            }
        }
        catch (InvalidOperationException ex)
        {
            // JsonDocument accepts an escaped lone surrogate such as "\uD800" but cannot turn it into text.
            throw new FormatException(
                "A selected value holds a string with an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.",
                ex);
        }
    }

    /// <summary>Checks whether <paramref name="input"/> holds exactly one valid JSON document.</summary>
    public static Task<JsonValidationResult> ValidateAsync(Stream input, CancellationToken cancellationToken = default) =>
        ValidateAsync(input, JsonSyntax.Strict, cancellationToken);

    /// <summary>
    /// Checks whether <paramref name="input"/> holds exactly one valid document in the given dialect. This checks the
    /// syntax only; <see cref="JsonConfigurationFile"/> also checks what .NET requires of a configuration file.
    /// </summary>
    public static async Task<JsonValidationResult> ValidateAsync(Stream input, JsonSyntax syntax, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        try
        {
            using var document = await ParseDocumentAsync(input, syntax, cancellationToken).ConfigureAwait(false);
            return JsonValidationResult.Valid(document.RootElement.ValueKind) with { Syntax = syntax };
        }
        catch (JsonException ex)
        {
            return JsonValidationResult.FromException(ex, syntax);
        }
    }

    /// <summary>Reads one strict JSON document; see <see cref="ParseDocumentAsync(Stream, JsonSyntax, CancellationToken)"/>.</summary>
    /// <exception cref="JsonException">The input is not UTF-8 or not valid JSON.</exception>
    internal static Task<JsonDocument> ParseDocumentAsync(Stream input, CancellationToken cancellationToken) =>
        ParseDocumentAsync(input, JsonSyntax.Strict, cancellationToken);

    /// <summary>
    /// Reads one JSON document in the given dialect. The text must be UTF-8 (or, for JSONC, UTF-16 or UTF-32 with a
    /// byte-order mark); a UTF-8 byte-order mark is skipped. See <see cref="JsonText.ReadAsync"/>.
    /// </summary>
    /// <exception cref="JsonException">The input is not in a valid encoding, or not a valid document.</exception>
    internal static async Task<JsonDocument> ParseDocumentAsync(Stream input, JsonSyntax syntax, CancellationToken cancellationToken)
    {
        var json = await JsonText.ReadAsync(input, syntax, cancellationToken).ConfigureAwait(false);
        return ParseDocument(json, syntax);
    }

    /// <summary>Parses UTF-8 text without a byte-order mark, as <see cref="JsonText.ToUtf8"/> returns it.</summary>
    /// <exception cref="JsonException">The text is not a valid document.</exception>
    internal static JsonDocument ParseDocument(ReadOnlyMemory<byte> json, JsonSyntax syntax)
    {
        if (JsonText.IsBlank(json.Span, syntax, out var hasComments))
        {
            // The parser's own message here talks about "isFinalBlock".
            throw new JsonException(
                hasComments ? "The input has only comments, no JSON value." : "The input is empty.",
                path: null,
                lineNumber: 0,
                bytePositionInLine: 0);
        }

        if (syntax == JsonSyntax.Jsonc)
        {
            return JsonDocument.Parse(json, Jsonc.DocumentOptions);
        }

        try
        {
            return JsonDocument.Parse(json, s_documentOptions);
        }
        catch (JsonException ex) when (IsValidJsonc(json.Span))
        {
            throw new JsoncOnlyException(ex);
        }
    }

    private static bool IsValidJsonc(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, Jsonc.ReaderOptions);
        try
        {
            while (reader.Read())
            {
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writer options shared by every command that emits JSON: relaxed escaping (so <c>é</c>, <c>&lt;</c> and
    /// <c>+</c> stay readable) and <c>\n</c> newlines on every platform.
    /// </summary>
    public static JsonWriterOptions CreateWriterOptions(bool indented, int indentSize = 2) => new()
    {
        Indented = indented,
        IndentSize = indentSize,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>The outcome of <see cref="JsonTools.ValidateAsync(Stream, JsonSyntax, CancellationToken)"/>.</summary>
/// <param name="IsValid">Whether the input is valid JSON.</param>
/// <param name="RootKind">The kind of the root value when the input is valid.</param>
/// <param name="Error">A description of the first error when the input is invalid.</param>
/// <param name="Line">The 1-based line of the first error, when known.</param>
/// <param name="Position">The 1-based byte position in that line, when known.</param>
/// <param name="Syntax">The dialect the input was read in, which <see cref="Describe"/> names.</param>
public sealed record JsonValidationResult(
    bool IsValid, JsonValueKind RootKind, string? Error, long? Line, long? Position, JsonSyntax Syntax = JsonSyntax.Strict)
{
    // The literals that the reader names when one is misspelt; see WithoutTextAfterLiteral.
    private static readonly string[] s_literals = ["true", "false", "null"];

    /// <summary>Creates a result for a valid document.</summary>
    public static JsonValidationResult Valid(JsonValueKind rootKind) => new(true, rootKind, null, null, null);

    /// <summary>
    /// Gets a value indicating whether the input, though not valid JSON, is valid JSONC: it has comments or trailing
    /// commas (see <see cref="JsoncOnlyException"/>).
    /// </summary>
    public bool IsValidJsonc { get; init; }

    /// <summary>Creates a result from a <see cref="JsonException"/>, with 1-based line and position.</summary>
    public static JsonValidationResult FromException(JsonException exception, JsonSyntax syntax = JsonSyntax.Strict)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return new JsonValidationResult(
            false, JsonValueKind.Undefined, MessageOf(exception), exception.LineNumber + 1, exception.BytePositionInLine + 1, syntax)
        {
            IsValidJsonc = exception is JsoncOnlyException,
        };
    }

    /// <summary>Gets a one-line, human-readable description of the error.</summary>
    public string Describe()
    {
        var dialect = Syntax == JsonSyntax.Jsonc ? "JSONC" : "JSON";
        return IsValid
            ? $"valid {dialect} ({RootKind.ToString().ToLowerInvariant()})"
            : Line is null
                ? $"invalid {dialect}: {Error}"
                : $"invalid {dialect} at line {Line}, position {Position}: {Error}";
    }

    /// <summary>
    /// Gets the message of a parser exception, without the position the parser appends to it, and without the rest of
    /// the input that the parser quotes after a misspelt <c>true</c>, <c>false</c> or <c>null</c>.
    /// </summary>
    internal static string MessageOf(JsonException exception)
    {
        // The reader appends " LineNumber: 0 | BytePositionInLine: 5." (0-based); positions are reported 1-based instead.
        // It is the last one: the input that a message quotes may hold the same words.
        var message = exception.Message;
        var suffix = message.LastIndexOf(" LineNumber:", StringComparison.Ordinal);
        if (suffix >= 0)
        {
            message = message[..suffix];
        }

        // Advice for the calling code, and talk of the reader's options, which a user of the tool cannot act on.
        return WithoutTextAfterLiteral(message)
            .Replace(" Change the reader options.", string.Empty, StringComparison.Ordinal)
            .Replace(" which is not supported in this mode.", ".", StringComparison.Ordinal);
    }

    /// <summary>
    /// Shortens "'tru, "Password": "..." }' is an invalid JSON literal. Expected the literal 'true'." to "'tru,' is
    /// ...": for a misspelt literal, the reader quotes everything from it to the end of the input, which may hold
    /// secrets, so only the letters that match the literal and the first one that does not (unless it is a space or a
    /// control character) are kept.
    /// </summary>
    private static string WithoutTextAfterLiteral(string message)
    {
        foreach (var literal in s_literals)
        {
            var tail = $"' is an invalid JSON literal. Expected the literal '{literal}'.";
            if (message.Length <= tail.Length || message[0] != '\'' || !message.EndsWith(tail, StringComparison.Ordinal))
            {
                continue;
            }

            var quoted = message.AsSpan(1, message.Length - tail.Length - 1);
            var kept = quoted.CommonPrefixLength(literal);
            if (kept < quoted.Length && !char.IsWhiteSpace(quoted[kept]) && !char.IsControl(quoted[kept]) && !char.IsSurrogate(quoted[kept]))
            {
                kept++;
            }

            return string.Concat("'", quoted[..kept], tail);
        }

        return message;
    }
}

/// <summary>The outcome of <see cref="JsonTools.CheckFormatAsync"/>.</summary>
/// <param name="FirstDifferentLine">
/// The 1-based number of the first line that differs from the formatted text, or <see langword="null"/> when the input
/// is already formatted.
/// </param>
public sealed record JsonFormatCheckResult(long? FirstDifferentLine)
{
    /// <summary>Gets a value indicating whether the input is already formatted.</summary>
    public bool IsFormatted => FirstDifferentLine is null;
}
