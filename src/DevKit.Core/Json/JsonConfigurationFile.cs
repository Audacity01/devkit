using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>What kind of problem stops .NET from loading a JSON configuration file.</summary>
public enum JsonConfigurationProblemKind
{
    /// <summary>The text is not valid JSONC. .NET fails with "Could not parse the JSON file.".</summary>
    InvalidJson,

    /// <summary>
    /// The bytes are not valid UTF-8, or not valid UTF-16 or UTF-32 after a byte-order mark. Unlike the others, .NET
    /// does not fail here: it reads such bytes as U+FFFD replacement characters, so the setting silently changes.
    /// </summary>
    InvalidEncoding,

    /// <summary>The top-level value is not an object.</summary>
    NotAnObject,

    /// <summary>Two values have the same configuration key, ignoring case.</summary>
    DuplicateKey,

    /// <summary>A property name or string value has an unpaired surrogate escape such as <c>\uD800</c>.</summary>
    InvalidString,
}

/// <summary>One configuration key and its value, as .NET loads them from a JSON file.</summary>
/// <param name="Key">The key, with <c>:</c> between levels and array indexes as levels, such as <c>Serilog:WriteTo:0:Name</c>.</param>
/// <param name="Value">
/// The value: strings unescaped, numbers as written, <c>True</c> or <c>False</c>, and <see langword="null"/> for
/// <c>null</c> and for an empty object; an empty array is an empty string. (These are .NET 10's rules; before .NET 10, a
/// JSON <c>null</c> was an empty string and an empty array was <see langword="null"/>.)
/// </param>
/// <param name="Line">The 1-based line of the property name, or of the array item, that sets the value.</param>
/// <param name="Position">The 1-based byte position in that line.</param>
public sealed record JsonConfigurationEntry(string Key, string? Value, long Line, long Position);

/// <summary>A reason .NET would not load a JSON configuration file.</summary>
/// <param name="Kind">What kind of problem it is.</param>
/// <param name="Message">What is wrong; it starts with .NET's own message where .NET has one.</param>
/// <param name="Line">The 1-based line, when known.</param>
/// <param name="Position">The 1-based byte position in that line, when known.</param>
/// <param name="Key">The configuration key, for <see cref="JsonConfigurationProblemKind.DuplicateKey"/> and a string value.</param>
public sealed record JsonConfigurationProblem(
    JsonConfigurationProblemKind Kind, string Message, long? Line, long? Position, string? Key = null)
{
    /// <summary>Gets a one-line, human-readable description, such as <c>invalid JSONC at line 3, position 5: ...</c>.</summary>
    public string Describe() => Line is null
        ? $"invalid JSONC: {Message}"
        : $"invalid JSONC at line {Line}, position {Position}: {Message}";
}

/// <summary>The configuration a JSON file holds, as <see cref="JsonConfigurationFile.ReadAsync"/> reads it.</summary>
/// <param name="Entries">The keys and values in the order they first appear; see <see cref="JsonConfigurationEntry"/>.</param>
/// <param name="Problems">
/// Every reason .NET would not load the file, in document order; empty when it would. .NET stops at the first.
/// </param>
public sealed record JsonConfigurationResult(
    IReadOnlyList<JsonConfigurationEntry> Entries, IReadOnlyList<JsonConfigurationProblem> Problems)
{
    /// <summary>Gets a value indicating whether .NET would load the file.</summary>
    public bool IsValid => Problems.Count == 0;
}

/// <summary>
/// Reads a JSON configuration file, such as <c>appsettings.json</c>, the way .NET's JSON configuration provider
/// (<c>JsonConfigurationFileParser</c> in <c>Microsoft.Extensions.Configuration.Json</c>) does, and reports what would
/// stop .NET from loading it, with line numbers.
/// </summary>
/// <remarks>
/// <para>
/// .NET reads the file as text (UTF-8, or UTF-16 or UTF-32 after a byte-order mark) and parses it as JSONC: comments
/// are skipped and trailing commas allowed (<see cref="Jsonc.DocumentOptions"/>). The top-level value must be an
/// object. It then flattens the document into keys: nested names joined with <c>:</c>, array items numbered from 0. Keys
/// ignore case, and a value whose key was already set fails the load with "A duplicate key '...' was found." That check
/// applies to values only: <c>{"a": {"b": 1}, "A": {"c": 2}}</c> is fine, but <c>{"a": {"b": 1}, "A": {"B": 2}}</c> and
/// <c>{"a:b": 1, "a": {"b": 2}}</c> are not. An empty object or array sets its own key without the check, so it
/// replaces an earlier value, while a later value fails on the key it set.
/// </para>
/// <para>
/// This class follows those rules exactly, with one deliberate difference: bytes that are not valid text in their
/// encoding are reported as <see cref="JsonConfigurationProblemKind.InvalidEncoding"/>, where .NET would silently read
/// them as U+FFFD. It also goes on after a problem, so it reports every duplicate key rather than only the first.
/// </para>
/// </remarks>
public static class JsonConfigurationFile
{
    // ConfigurationPath.KeyDelimiter.
    private const string KeyDelimiter = ":";

    /// <summary>Reads a JSON configuration file from <paramref name="input"/>.</summary>
    public static async Task<JsonConfigurationResult> ReadAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        ReadOnlyMemory<byte> json;
        try
        {
            json = await JsonText.ReadAsync(input, JsonSyntax.Jsonc, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            return Failed(JsonConfigurationProblemKind.InvalidEncoding, ex);
        }

        return Read(json);
    }

    /// <summary>Reads UTF-8 text without a byte-order mark.</summary>
    internal static JsonConfigurationResult Read(ReadOnlyMemory<byte> json)
    {
        // The same parse as .NET's, so syntax errors are the same errors at the same places.
        JsonValueKind rootKind;
        try
        {
            using var document = JsonTools.ParseDocument(json, JsonSyntax.Jsonc);
            rootKind = document.RootElement.ValueKind;
        }
        catch (JsonException ex)
        {
            return Failed(JsonConfigurationProblemKind.InvalidJson, ex);
        }

        var reader = new Utf8JsonReader(json.Span, Jsonc.ReaderOptions);
        reader.Read();
        if (rootKind != JsonValueKind.Object)
        {
            var (line, position) = JsonText.Locate(json.Span, (int)reader.TokenStartIndex);
            return new JsonConfigurationResult(
                [],
                [new JsonConfigurationProblem(
                    JsonConfigurationProblemKind.NotAnObject,
                    $"Top-level JSON element must be an object. Instead, '{rootKind}' was found.",
                    line + 1,
                    position + 1)]);
        }

        return new Flattener(json.Span).Run(ref reader);
    }

    private static JsonConfigurationResult Failed(JsonConfigurationProblemKind kind, JsonException exception) => new(
        [],
        [new JsonConfigurationProblem(
            kind, JsonValidationResult.MessageOf(exception), exception.LineNumber + 1, exception.BytePositionInLine + 1)]);

    /// <summary>
    /// Walks the document as <c>JsonConfigurationFileParser</c> does (its <c>VisitObjectElement</c>,
    /// <c>VisitArrayElement</c> and <c>VisitValue</c>), with a reader instead of a <see cref="JsonDocument"/> so that
    /// every key has a position.
    /// </summary>
    private sealed class Flattener
    {
        private readonly List<long> _lineStarts = [0];
        private readonly List<JsonConfigurationEntry> _entries = [];
        private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<JsonConfigurationProblem> _problems = [];
        private readonly Stack<Frame> _frames = new();

        public Flattener(ReadOnlySpan<byte> json)
        {
            var offset = 0;
            int next;
            while ((next = json[offset..].IndexOf((byte)'\n')) >= 0)
            {
                offset += next + 1;
                _lineStarts.Add(offset);
            }
        }

        public JsonConfigurationResult Run(ref Utf8JsonReader reader)
        {
            // The reader is on the root object, which has no key of its own.
            _frames.Push(new Frame(Path: null, IsArray: false, Offset: reader.TokenStartIndex));
            string? key = null;
            long keyOffset = 0;
            while (reader.Read())
            {
                var frame = _frames.Peek();
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        frame.Count++;
                        if (!TryGetString(ref reader, out var name))
                        {
                            AddProblem(
                                JsonConfigurationProblemKind.InvalidString,
                                "A property name has an unpaired surrogate escape such as \\uD800, which .NET cannot read.",
                                reader.TokenStartIndex);
                            reader.Skip(); // its value
                            continue;
                        }

                        key = Combine(frame.Path, name);
                        keyOffset = reader.TokenStartIndex;
                        continue;

                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        _frames.Pop();
                        if (frame.Count == 0 && frame.Path is not null)
                        {
                            // An empty object sets its key to null and an empty array to "", replacing any earlier value
                            // without the duplicate check (SetNullIfElementIsEmpty and SetEmptyIfElementIsEmpty).
                            Set(frame.Path, frame.IsArray ? string.Empty : null, frame.Offset);
                        }

                        continue;
                }

                // A value: of the property just read, or the next item of an array.
                if (frame.IsArray)
                {
                    key = Combine(frame.Path, frame.Count.ToString(CultureInfo.InvariantCulture));
                    keyOffset = reader.TokenStartIndex;
                    frame.Count++;
                }

                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        _frames.Push(new Frame(key, reader.TokenType == JsonTokenType.StartArray, keyOffset));
                        break;
                    default:
                        AddValue(ref reader, key!, keyOffset);
                        break;
                }
            }

            return new JsonConfigurationResult(_entries, _problems);
        }

        private static string Combine(string? path, string name) => path is null ? name : string.Concat(path, KeyDelimiter, name);

        private static bool TryGetString(ref Utf8JsonReader reader, out string value)
        {
            try
            {
                value = reader.GetString()!;
                return true;
            }
            catch (InvalidOperationException)
            {
                value = string.Empty;
                return false;
            }
        }

        private void AddValue(ref Utf8JsonReader reader, string key, long offset)
        {
            // .NET checks the key before it reads the value.
            if (_index.TryGetValue(key, out var existing))
            {
                var first = _entries[existing];
                var where = string.Equals(first.Key, key, StringComparison.Ordinal)
                    ? $"it is already set at line {first.Line}"
                    : $"it is already set at line {first.Line} as '{first.Key}' (keys ignore case)";
                AddProblem(
                    JsonConfigurationProblemKind.DuplicateKey,
                    $"A duplicate key '{key}' was found; {where}.",
                    offset,
                    key);
                return;
            }

            string? value;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    if (!TryGetString(ref reader, out var text))
                    {
                        AddProblem(
                            JsonConfigurationProblemKind.InvalidString,
                            $"The value of '{key}' has an unpaired surrogate escape such as \\uD800, which .NET cannot read.",
                            reader.TokenStartIndex,
                            key);
                    }

                    value = text;
                    break;
                case JsonTokenType.Number:
                    value = Encoding.UTF8.GetString(reader.ValueSpan);
                    break;
                case JsonTokenType.True:
                    value = bool.TrueString;
                    break;
                case JsonTokenType.False:
                    value = bool.FalseString;
                    break;
                default: // Null
                    value = null;
                    break;
            }

            Set(key, value, offset);
        }

        private void Set(string key, string? value, long offset)
        {
            var (line, position) = Locate(offset);
            if (_index.TryGetValue(key, out var existing))
            {
                // Like a dictionary's indexer: the key keeps the spelling it was first added with.
                _entries[existing] = new JsonConfigurationEntry(_entries[existing].Key, value, line, position);
            }
            else
            {
                _index.Add(key, _entries.Count);
                _entries.Add(new JsonConfigurationEntry(key, value, line, position));
            }
        }

        private void AddProblem(JsonConfigurationProblemKind kind, string message, long offset, string? key = null)
        {
            var (line, position) = Locate(offset);
            _problems.Add(new JsonConfigurationProblem(kind, message, line, position, key));
        }

        private (long Line, long Position) Locate(long offset)
        {
            var index = _lineStarts.BinarySearch(offset);
            var line = index >= 0 ? index : ~index - 1;
            return (line + 1, offset - _lineStarts[line] + 1);
        }
    }

    /// <summary>An open object or array: its key (<see langword="null"/> for the root), and how many members or items it has so far.</summary>
    private sealed record Frame(string? Path, bool IsArray, long Offset)
    {
        public int Count { get; set; }
    }
}
