using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevKit.Core.Json;

namespace DevKit.Core.Config;

/// <summary>One key whose value <see cref="JsonSubstitution.Substitute"/> replaced.</summary>
/// <param name="Key">
/// The key as the file spells it, with <c>.</c> between levels and array indexes as numbers, such as
/// <c>ConnectionStrings.Default</c> or <c>Items.0.Name</c>.
/// </param>
/// <param name="Variable">The name of the variable whose value replaced the key's value.</param>
public sealed record SubstitutedKey(string Key, string Variable);

/// <summary>The outcome of <see cref="JsonSubstitution.Substitute"/>.</summary>
/// <param name="Text">The new text of the file: the original text with the substituted values in place.</param>
/// <param name="Keys">The keys that variables matched, in document order and each once; empty when none did.</param>
/// <param name="IsChanged">
/// Whether <paramref name="Text"/> differs from the original. A key can match and keep its text, when the variable holds
/// the value the file already has.
/// </param>
public sealed record JsonSubstitutionResult(string Text, IReadOnlyList<SubstitutedKey> Keys, bool IsChanged);

/// <summary>A substitution cannot be done. The message names variables and keys, never a value.</summary>
public sealed class ConfigSubstitutionException : Exception
{
    /// <summary>Creates an exception without a message.</summary>
    public ConfigSubstitutionException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public ConfigSubstitutionException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    public ConfigSubstitutionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Substitutes variables into a JSON or JSONC file the way the archived <c>microsoft/variable-substitution</c> GitHub
/// Action does: a variable named after an existing key replaces that key's value, and no key is ever added.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which keys.</b> Every key in the file is split into keys the way variable names are (see
/// <see cref="SubstitutionVariables"/>), so a variable named <c>ConnectionStrings.Default</c> matches the nested key
/// <c>{"ConnectionStrings": {"Default": ...}}</c> and also a key spelled <c>"ConnectionStrings.Default"</c> or
/// <c>"ConnectionStrings:Default"</c>. Array items are keys too, numbered from 0. Keys match case-sensitively. A variable
/// that names an object or an array replaces it whole, and variables that name keys inside it are then not used.
/// </para>
/// <para>
/// <b>Types</b> follow the value the key has in the file, as in the action: a string stays a string; a number becomes
/// the variable's number when the value (without surrounding spaces) is a JSON number, and a string otherwise; a boolean
/// becomes <c>true</c> or <c>false</c> for exactly those words, and a string otherwise; an object, an array or
/// <c>null</c> becomes the value parsed as JSON (any JSON value, written on one line), or a string when it is not JSON.
/// </para>
/// <para>
/// <b>Formatting.</b> Only the bytes of the replaced values change: comments, whitespace, line endings, key order and
/// trailing commas everywhere else stay as they are. A replaced object or array loses the comments inside it.
/// </para>
/// </remarks>
public static partial class JsonSubstitution
{
    /// <summary>Replaces the values of the keys in <paramref name="text"/> that <paramref name="variables"/> name.</summary>
    /// <param name="text">The file's text: JSON, or JSONC as .NET reads <c>appsettings.json</c>.</param>
    /// <param name="variables">The variables to substitute.</param>
    /// <exception cref="JsonException">The text is not valid JSONC. The message holds the line and position.</exception>
    /// <exception cref="ConfigSubstitutionException">
    /// Two variables with different values name the same key, such as <c>A.B</c> and <c>A__B</c>; or the value for a
    /// key is not valid Unicode text (it has an unpaired surrogate).
    /// </exception>
    public static JsonSubstitutionResult Substitute(string text, SubstitutionVariables variables)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(variables);

        var json = Encoding.UTF8.GetBytes(text);
        using (JsonTools.ParseDocument(json, JsonSyntax.Jsonc))
        {
            // Parsing first gives the same errors, at the same positions, as the json commands; the walk below can
            // then read without failing.
        }

        var walker = new Walker();
        var reader = new Utf8JsonReader(json, Jsonc.ReaderOptions);
        reader.Read();
        walker.VisitValue(ref reader, variables.Root, path: null);
        if (walker.Replacements.Count == 0)
        {
            return new JsonSubstitutionResult(text, [], IsChanged: false);
        }

        var output = new ArrayBufferWriter<byte>(json.Length + 256);
        var position = 0;
        foreach (var replacement in walker.Replacements)
        {
            output.Write(json.AsSpan(position, replacement.Start - position));
            output.Write(replacement.Value);
            position = replacement.End;
        }

        output.Write(json.AsSpan(position));
        var newText = Encoding.UTF8.GetString(output.WrittenSpan);
        var keys = walker.Replacements.Select(r => r.Key).DistinctBy(key => key.Key, StringComparer.Ordinal).ToList();
        return new JsonSubstitutionResult(newText, keys, !string.Equals(newText, text, StringComparison.Ordinal));
    }

    /// <summary>
    /// Gets the format that a file which is not valid JSON is probably in, when it is one of the other two that
    /// <c>microsoft/variable-substitution</c> handles: <c>XML</c> for a <c>*.xml</c> or <c>*.config</c> file or text that
    /// starts with <c>&lt;</c>, and <c>YAML</c> for a <c>*.yml</c> or <c>*.yaml</c> file. Otherwise <see langword="null"/>.
    /// </summary>
    public static string? GuessOtherFormat(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);

        var extension = Path.GetExtension(path);
        if (extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase))
        {
            return "YAML";
        }

        return extension.Equals(".xml", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".config", StringComparison.OrdinalIgnoreCase)
            || text.AsSpan().TrimStart().StartsWith('<')
            ? "XML"
            : null;
    }

    /// <summary>
    /// The value for a key, written in the type of the value it replaces (see the remarks on <see cref="JsonSubstitution"/>).
    /// </summary>
    private static byte[] Encode(JsonTokenType kind, string name, string value)
    {
        if (!IsValidUnicode(value))
        {
            // The JSON writer would quietly write U+FFFD instead, which changes the value. Say nothing about the value
            // itself: it may be a secret.
            throw new ConfigSubstitutionException($"The value of '{name}' is not valid Unicode text: it has an unpaired surrogate.");
        }

        return kind switch
        {
            JsonTokenType.Number when JsonNumber().IsMatch(value.Trim()) => Encoding.UTF8.GetBytes(value.Trim()),
            JsonTokenType.True or JsonTokenType.False when value is "true" or "false" => Encoding.UTF8.GetBytes(value),
            JsonTokenType.Null or JsonTokenType.StartObject or JsonTokenType.StartArray => TryEncodeJson(value) ?? EncodeString(value),
            _ => EncodeString(value),
        };
    }

    private static bool IsValidUnicode(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[]? TryEncodeJson(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false)))
            {
                document.RootElement.WriteTo(writer);
            }

            return buffer.WrittenSpan.ToArray();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // Not JSON, or JSON with an escaped unpaired surrogate that cannot be written as text (.NET 10 throws
            // InvalidOperationException for that, .NET 11 ArgumentException): like the action, use the value as a string.
            return null;
        }
    }

    private static byte[] EncodeString(string value)
    {
        var buffer = new ArrayBufferWriter<byte>(value.Length + 2);
        using (var writer = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false)))
        {
            writer.WriteStringValue(value);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static string Combine(string? path, string key) => path is null ? key : string.Concat(path, ".", key);

    private static string? TryGetString(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString();
        }
        catch (InvalidOperationException)
        {
            return null; // an escaped unpaired surrogate: no variable can name it
        }
    }

    // A JSON number (RFC 8259): no leading '+' or zeros, digits on both sides of a '.', and an optional exponent.
    [GeneratedRegex(@"^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();

    /// <summary>The bytes from <paramref name="Start"/> up to <paramref name="End"/> become <paramref name="Value"/>.</summary>
    private sealed record Replacement(int Start, int End, byte[] Value, SubstitutedKey Key);

    /// <summary>
    /// Walks the document as the action's <c>substituteJsonVariable</c> does, following the variables' tree of keys
    /// down the document's objects and arrays, and records the bytes to replace.
    /// </summary>
    private sealed class Walker
    {
        public List<Replacement> Replacements { get; } = [];

        /// <summary>Visits the value the reader is on; <paramref name="node"/> is the key it belongs to, if any variable names one.</summary>
        public void VisitValue(ref Utf8JsonReader reader, VariableNode? node, string? path)
        {
            if (node is null)
            {
                reader.Skip(); // to the end of an object or array; nothing for other values
                return;
            }

            if (node.IsVariable)
            {
                Replace(ref reader, node, path!);
                return;
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    VisitObject(ref reader, node, path);
                    break;
                case JsonTokenType.StartArray:
                    VisitArray(ref reader, node, path);
                    break;
                default:
                    // A string, number, boolean or null has no keys inside it.
                    break;
            }
        }

        private void VisitObject(ref Utf8JsonReader reader, VariableNode node, string? path)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = TryGetString(ref reader);
                reader.Read();
                var child = name is null ? null : node.Find(SubstitutionVariables.SplitKeyPath(name));
                VisitValue(ref reader, child, Combine(path, name ?? string.Empty));
            }
        }

        private void VisitArray(ref Utf8JsonReader reader, VariableNode node, string? path)
        {
            var index = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                var key = index.ToString(CultureInfo.InvariantCulture);
                VisitValue(ref reader, node.Find([key]), Combine(path, key));
                index++;
            }
        }

        private void Replace(ref Utf8JsonReader reader, VariableNode node, string path)
        {
            var (name, value) = node.Variables[0];
            if (node.Variables.Any(variable => !string.Equals(variable.Value, value, StringComparison.Ordinal)))
            {
                throw new ConfigSubstitutionException(
                    $"The variables {Names(node.Variables)} name the same key, '{path}', with different values; set only one of them.");
            }

            var kind = reader.TokenType;
            var start = (int)reader.TokenStartIndex;
            int end;
            if (kind is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                reader.Skip();
                end = (int)reader.TokenStartIndex + 1; // past the closing '}' or ']'
            }
            else
            {
                // A string's ValueSpan is its raw, still escaped, text without the quotes.
                end = start + reader.ValueSpan.Length + (kind == JsonTokenType.String ? 2 : 0);
            }

            Replacements.Add(new Replacement(start, end, Encode(kind, name, value), new SubstitutedKey(path, name)));
        }

        private static string Names(IReadOnlyList<KeyValuePair<string, string>> variables)
        {
            var names = variables.Select(variable => $"'{variable.Key}'").ToList();
            return names.Count == 2
                ? $"{names[0]} and {names[1]}"
                : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
        }
    }
}
