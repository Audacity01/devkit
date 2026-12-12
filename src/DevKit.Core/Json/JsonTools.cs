using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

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
}

/// <summary>Formats, minifies and validates JSON documents.</summary>
public static class JsonTools
{
    /// <summary>The largest indentation <see cref="JsonFormatOptions.IndentSize"/> accepts.</summary>
    public const int MaxIndentSize = 16;

    private static readonly byte[] s_newLine = [(byte)'\n'];
    private static readonly byte[] s_utf8Bom = [0xEF, 0xBB, 0xBF];

    private static readonly JsonDocumentOptions s_documentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>
    /// Reads one JSON document from <paramref name="input"/> and writes it to <paramref name="output"/>,
    /// indented or minified, followed by a newline. Non-ASCII characters are written as-is rather than
    /// re-escaped as <c>\uXXXX</c>.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON or not UTF-8.</exception>
    public static async Task FormatAsync(
        Stream input, Stream output, JsonFormatOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.IndentSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.IndentSize, MaxIndentSize);

        using var document = await ParseDocumentAsync(input, cancellationToken).ConfigureAwait(false);

        await using (var writer = new Utf8JsonWriter(output, CreateWriterOptions(options.Indented, options.IndentSize)))
        {
            document.WriteTo(writer);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await output.WriteAsync(s_newLine, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks whether <paramref name="input"/> holds exactly one valid JSON document.</summary>
    public static async Task<JsonValidationResult> ValidateAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        try
        {
            using var document = await ParseDocumentAsync(input, cancellationToken).ConfigureAwait(false);
            return JsonValidationResult.Valid(document.RootElement.ValueKind);
        }
        catch (JsonException ex)
        {
            return JsonValidationResult.FromException(ex);
        }
    }

    /// <summary>
    /// Reads one JSON document. JSON text must be UTF-8 (RFC 8259), and <see cref="JsonDocument"/> does not check the
    /// bytes inside strings: without this check, input such as Windows-1252 text would pass validation and be
    /// written back with U+FFFD replacement characters. A UTF-8 byte-order mark is skipped.
    /// </summary>
    /// <exception cref="JsonException">The input is not UTF-8 or not valid JSON.</exception>
    internal static async Task<JsonDocument> ParseDocumentAsync(Stream input, CancellationToken cancellationToken)
    {
        // JsonDocument holds the whole document in memory anyway. Disposing a MemoryStream does not release its
        // array (it owns no unmanaged resources), so the document can keep using it.
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        ReadOnlyMemory<byte> json = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        if (json.Span.StartsWith(s_utf8Bom))
        {
            json = json[s_utf8Bom.Length..];
        }

        if (!Utf8.IsValid(json.Span))
        {
            throw InvalidUtf8(json.Span);
        }

        if (json.Span.Trim(" \t\r\n"u8).IsEmpty)
        {
            // The parser's own message here talks about "isFinalBlock".
            throw new JsonException("The input is empty.", path: null, lineNumber: 0, bytePositionInLine: 0);
        }

        return JsonDocument.Parse(json, s_documentOptions);
    }

    private static JsonException InvalidUtf8(ReadOnlySpan<byte> json)
    {
        var offset = 0;
        while (Rune.DecodeFromUtf8(json[offset..], out _, out var consumed) == OperationStatus.Done)
        {
            offset += consumed;
        }

        var before = json[..offset];
        var line = before.Count((byte)'\n');
        var position = offset - (before.LastIndexOf((byte)'\n') + 1);
        return new JsonException(
            $"The input is not UTF-8 (byte 0x{json[offset]:X2}); JSON text must be UTF-8.", path: null, line, position);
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

/// <summary>The outcome of <see cref="JsonTools.ValidateAsync"/>.</summary>
/// <param name="IsValid">Whether the input is valid JSON.</param>
/// <param name="RootKind">The kind of the root value when the input is valid.</param>
/// <param name="Error">A description of the first error when the input is invalid.</param>
/// <param name="Line">The 1-based line of the first error, when known.</param>
/// <param name="Position">The 1-based byte position in that line, when known.</param>
public sealed record JsonValidationResult(
    bool IsValid, JsonValueKind RootKind, string? Error, long? Line, long? Position)
{
    /// <summary>Creates a result for a valid document.</summary>
    public static JsonValidationResult Valid(JsonValueKind rootKind) => new(true, rootKind, null, null, null);

    /// <summary>Creates a result from a <see cref="JsonException"/>, with 1-based line and position.</summary>
    public static JsonValidationResult FromException(JsonException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // The reader appends " LineNumber: 0 | BytePositionInLine: 5." (0-based); report 1-based values instead.
        var message = exception.Message;
        var suffix = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        if (suffix >= 0)
        {
            message = message[..suffix];
        }

        // Advice for the calling code, which a user of the tool cannot act on.
        message = message.Replace(" Change the reader options.", string.Empty, StringComparison.Ordinal);

        return new JsonValidationResult(
            false, JsonValueKind.Undefined, message, exception.LineNumber + 1, exception.BytePositionInLine + 1);
    }

    /// <summary>Gets a one-line, human-readable description of the error.</summary>
    public string Describe() => IsValid
        ? $"valid JSON ({RootKind.ToString().ToLowerInvariant()})"
        : Line is null
            ? $"invalid JSON: {Error}"
            : $"invalid JSON at line {Line}, position {Position}: {Error}";
}
