using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>The kind of a <see cref="JsonDifference"/>.</summary>
public enum JsonDiffKind
{
    /// <summary>Only the right document has a value at the path.</summary>
    Added,

    /// <summary>Only the left document has a value at the path.</summary>
    Removed,

    /// <summary>Both documents have a value at the path, and the values differ.</summary>
    Changed,
}

/// <summary>One difference between two JSON documents, as found by <see cref="JsonDiff.Compare"/>.</summary>
/// <param name="Kind">Whether the value was added, removed or changed.</param>
/// <param name="Path">Where the value is, such as <c>$.items[0].name</c> or <c>$['café']</c>.</param>
/// <param name="Left">The left value, or <see langword="default"/> (<see cref="JsonValueKind.Undefined"/>) when it was added.</param>
/// <param name="Right">The right value, or <see langword="default"/> (<see cref="JsonValueKind.Undefined"/>) when it was removed.</param>
public readonly record struct JsonDifference(JsonDiffKind Kind, string Path, JsonElement Left, JsonElement Right);

/// <summary>
/// Compares two JSON documents by structure and value rather than by text.
/// </summary>
/// <remarks>
/// <para>
/// The order of an object's members does not matter, array items are compared by index, strings are compared
/// ordinally after unescaping (no Unicode normalization or case folding), and numbers are compared by their exact
/// decimal value, so <c>1</c>, <c>1.0</c> and <c>1e0</c> are equal while <c>9007199254740993</c> and
/// <c>9007199254740992</c> are not (no rounding to <see cref="double"/>). Values of different kinds, such as
/// <c>1</c> and <c>"1"</c>, are a change of the whole value; the comparison does not descend into them.
/// </para>
/// <para>
/// Paths start at <c>$</c> (the root). A member whose name is an ASCII identifier (a letter or <c>_</c>, then
/// letters, digits or <c>_</c>) is written <c>.name</c>; any other name is written in brackets and single quotes,
/// <c>['first name']</c>, escaped as in RFC 9535 normalized paths. Array items are written <c>[0]</c>. Differences
/// come in path order: an object's members by name in ordinal (UTF-16 code unit) order, array items by index.
/// </para>
/// </remarks>
public static class JsonDiff
{
    /// <summary>The path of the root value.</summary>
    public const string RootPath = "$";

    private const int FlushThreshold = 64 * 1024;

    private static readonly byte[] s_newLine = [(byte)'\n'];

    /// <summary>
    /// Reads one JSON document for <see cref="Compare"/>: UTF-8, with no comments or trailing commas, as for
    /// <see cref="JsonTools.FormatAsync"/>. Two more rules make the comparison well defined: an object may not have
    /// the same property name twice, and strings may not contain an unpaired surrogate escape such as <c>\ud800</c>.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON or not UTF-8.</exception>
    /// <exception cref="InvalidDataException">
    /// The input is valid JSON (<see cref="JsonTools.ValidateAsync(Stream, JsonSyntax, CancellationToken)"/> accepts it) but breaks one of those two rules, so
    /// it cannot be compared; the message says where.
    /// </exception>
    public static Task<JsonDocument> ReadDocumentAsync(Stream input, CancellationToken cancellationToken = default) =>
        ReadDocumentAsync(input, JsonSyntax.Strict, cancellationToken);

    /// <summary>
    /// Reads one document for <see cref="Compare"/> in the given dialect; with <see cref="JsonSyntax.Jsonc"/>, comments
    /// and trailing commas are allowed (and ignored). See <see cref="ReadDocumentAsync(Stream, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON (or JSONC) or not in a valid encoding.</exception>
    /// <exception cref="InvalidDataException">
    /// The input is valid but repeats a property name in an object or has an unpaired surrogate escape.
    /// </exception>
    public static async Task<JsonDocument> ReadDocumentAsync(Stream input, JsonSyntax syntax, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var document = await JsonTools.ParseDocumentAsync(input, syntax, cancellationToken).ConfigureAwait(false);
        try
        {
            CheckComparable(document.RootElement, new List<PathSegment>());
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Compares <paramref name="left"/> with <paramref name="right"/> and returns their differences in path order,
    /// lazily. Both elements must stay valid (their documents undisposed) while the result is enumerated.
    /// </summary>
    /// <remarks>
    /// Property names must be unique and strings must be valid Unicode, as <see cref="ReadDocumentAsync(Stream, JsonSyntax, CancellationToken)"/> checks;
    /// a repeated name throws <see cref="ArgumentException"/> during the enumeration.
    /// </remarks>
    /// <exception cref="ArgumentException">Either element is <see langword="default"/>.</exception>
    public static IEnumerable<JsonDifference> Compare(
        JsonElement left, JsonElement right, CancellationToken cancellationToken = default)
    {
        if (left.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The element has no value.", nameof(left));
        }

        if (right.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The element has no value.", nameof(right));
        }

        return CompareCore(left, right, cancellationToken);
    }

    /// <summary>
    /// Writes one line per difference to <paramref name="output"/> as UTF-8 text: <c>+ path value</c> for an added
    /// value, <c>- path value</c> for a removed one and <c>~ path old -> new</c> for a change. Values are written as
    /// one-line JSON with non-ASCII text kept readable.
    /// </summary>
    /// <returns>The number of differences written.</returns>
    public static async Task<int> WriteTextAsync(
        IEnumerable<JsonDifference> differences, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(differences);
        ArgumentNullException.ThrowIfNull(output);

        var buffer = new ArrayBufferWriter<byte>(FlushThreshold + 4096);
        using var json = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false));
        var count = 0;
        foreach (var difference in differences)
        {
            count++;
            WriteLine(buffer, json, difference);
            if (buffer.WrittenCount >= FlushThreshold)
            {
                await output.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
                buffer.ResetWrittenCount();
            }
        }

        await output.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    /// <summary>
    /// Writes the differences to <paramref name="output"/> as an indented JSON array of
    /// <c>{"op", "path", "left", "right"}</c> objects, followed by a newline. <c>op</c> is <c>added</c>,
    /// <c>removed</c> or <c>changed</c>; <c>left</c> is left out for an added value and <c>right</c> for a removed
    /// one, so a JSON <c>null</c> value is never confused with a missing one.
    /// </summary>
    /// <returns>The number of differences written.</returns>
    public static async Task<int> WriteJsonAsync(
        IEnumerable<JsonDifference> differences, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(differences);
        ArgumentNullException.ThrowIfNull(output);

        var count = 0;
        await using (var json = new Utf8JsonWriter(output, JsonTools.CreateWriterOptions(indented: true)))
        {
            json.WriteStartArray();
            foreach (var difference in differences)
            {
                count++;
                json.WriteStartObject();
                json.WriteString("op", OperationName(difference.Kind));
                json.WriteString("path", difference.Path);
                if (difference.Left.ValueKind != JsonValueKind.Undefined)
                {
                    json.WritePropertyName("left");
                    difference.Left.WriteTo(json);
                }

                if (difference.Right.ValueKind != JsonValueKind.Undefined)
                {
                    json.WritePropertyName("right");
                    difference.Right.WriteTo(json);
                }

                json.WriteEndObject();
                if (json.BytesPending >= FlushThreshold)
                {
                    await json.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            json.WriteEndArray();
            await json.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await output.WriteAsync(s_newLine, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    /// <summary>Gets the <c>op</c> value that <see cref="WriteJsonAsync"/> writes for <paramref name="kind"/>.</summary>
    public static string OperationName(JsonDiffKind kind) => kind switch
    {
        JsonDiffKind.Added => "added",
        JsonDiffKind.Removed => "removed",
        JsonDiffKind.Changed => "changed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown difference kind."),
    };

    /// <summary>Gets the path of the member <paramref name="name"/> of the object at <paramref name="path"/>.</summary>
    internal static string MemberPath(string path, string name)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(name);

        if (IsIdentifier(name))
        {
            return string.Concat(path, ".", name);
        }

        var builder = new StringBuilder(path.Length + name.Length + 4).Append(path).Append("['");
        foreach (var c in name)
        {
            _ = c switch
            {
                '\'' => builder.Append("\\'"),
                '\\' => builder.Append("\\\\"),
                '\b' => builder.Append("\\b"),
                '\f' => builder.Append("\\f"),
                '\n' => builder.Append("\\n"),
                '\r' => builder.Append("\\r"),
                '\t' => builder.Append("\\t"),
                < ' ' => builder.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture)),
                _ => builder.Append(c),
            };
        }

        return builder.Append("']").ToString();
    }

    /// <summary>Gets the path of item <paramref name="index"/> of the array at <paramref name="path"/>.</summary>
    internal static string IndexPath(string path, int index)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        return string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]");
    }

    /// <summary>
    /// Gets whether two JSON number tokens have the same exact decimal value, for example <c>1</c>, <c>1.0</c>,
    /// <c>10E-1</c> and <c>0.1e1</c>. Zero is zero whatever its sign. There is no rounding: <c>0.1</c> and
    /// <c>0.10000000000000001</c> differ, and so do <c>1e400</c> and <c>1e401</c>, which are both infinity as
    /// <see cref="double"/>.
    /// </summary>
    /// <exception cref="FormatException">Either value is not a JSON number.</exception>
    internal static bool NumbersEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right) =>
        left.SequenceEqual(right) || DecimalValue.Parse(left).Equals(DecimalValue.Parse(right));

    private static IEnumerable<JsonDifference> CompareCore(
        JsonElement left, JsonElement right, CancellationToken cancellationToken)
    {
        var outcome = Classify(left, right);
        if (outcome == Outcome.Equal)
        {
            yield break;
        }

        if (outcome != Outcome.Descend)
        {
            yield return new JsonDifference((JsonDiffKind)outcome, RootPath, left, right);
            yield break;
        }

        var stack = new Stack<ContainerPair>();
        stack.Push(ContainerPair.Create(RootPath, left, right));
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pair = stack.Peek();
            if (!pair.MoveNext(out var leftChild, out var rightChild))
            {
                stack.Pop();
                continue;
            }

            outcome = Classify(leftChild, rightChild);
            if (outcome == Outcome.Equal)
            {
                continue;
            }

            var path = pair.CurrentPath();
            if (outcome == Outcome.Descend)
            {
                stack.Push(ContainerPair.Create(path, leftChild, rightChild));
            }
            else
            {
                yield return new JsonDifference((JsonDiffKind)outcome, path, leftChild, rightChild);
            }
        }
    }

    private static Outcome Classify(JsonElement left, JsonElement right)
    {
        if (left.ValueKind == JsonValueKind.Undefined)
        {
            return Outcome.Added;
        }

        if (right.ValueKind == JsonValueKind.Undefined)
        {
            return Outcome.Removed;
        }

        if (left.ValueKind != right.ValueKind)
        {
            return Outcome.Changed;
        }

        var leftRaw = JsonMarshal.GetRawUtf8Value(left);
        var rightRaw = JsonMarshal.GetRawUtf8Value(right);
        return left.ValueKind switch
        {
            // Identical text is an identical value (names are unique), so equal subtrees are skipped quickly.
            JsonValueKind.Object or JsonValueKind.Array => leftRaw.SequenceEqual(rightRaw) ? Outcome.Equal : Outcome.Descend,
            JsonValueKind.String => StringsEqual(left, leftRaw, right, rightRaw) ? Outcome.Equal : Outcome.Changed,
            JsonValueKind.Number => NumbersEqual(leftRaw, rightRaw) ? Outcome.Equal : Outcome.Changed,
            _ => Outcome.Equal, // true, false or null: the same kind is the same value
        };
    }

    private static bool StringsEqual(JsonElement left, ReadOnlySpan<byte> leftRaw, JsonElement right, ReadOnlySpan<byte> rightRaw)
    {
        if (leftRaw.SequenceEqual(rightRaw))
        {
            return true;
        }

        // Without escapes the raw UTF-8 is the value, so different bytes are different strings.
        if (!leftRaw.Contains((byte)'\\') && !rightRaw.Contains((byte)'\\'))
        {
            return false;
        }

        return string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal);
    }

    private static bool IsIdentifier(string name)
    {
        if (name.Length == 0 || !(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        foreach (var c in name.AsSpan(1))
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteLine(ArrayBufferWriter<byte> buffer, Utf8JsonWriter json, JsonDifference difference)
    {
        var sign = difference.Kind switch
        {
            JsonDiffKind.Added => (byte)'+',
            JsonDiffKind.Removed => (byte)'-',
            _ => (byte)'~',
        };
        WriteBytes(buffer, [sign, (byte)' ']);
        var pathBytes = buffer.GetSpan(Encoding.UTF8.GetMaxByteCount(difference.Path.Length));
        buffer.Advance(Encoding.UTF8.GetBytes(difference.Path, pathBytes));
        WriteBytes(buffer, " "u8);
        if (difference.Kind == JsonDiffKind.Changed)
        {
            WriteValue(json, difference.Left);
            WriteBytes(buffer, " -> "u8);
            WriteValue(json, difference.Right);
        }
        else
        {
            WriteValue(json, difference.Kind == JsonDiffKind.Added ? difference.Right : difference.Left);
        }

        WriteBytes(buffer, s_newLine);
    }

    private static void WriteValue(Utf8JsonWriter json, JsonElement value)
    {
        // Each value is its own top-level JSON text; Reset clears the writer's state but keeps its buffer.
        json.Reset();
        value.WriteTo(json);
        json.Flush();
    }

    private static void WriteBytes(ArrayBufferWriter<byte> buffer, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(buffer.GetSpan(bytes.Length));
        buffer.Advance(bytes.Length);
    }

    /// <summary>Rejects repeated property names and unpaired surrogate escapes, reporting where they are.</summary>
    private static void CheckComparable(JsonElement element, List<PathSegment> path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!TryGetName(property, out var name))
                    {
                        throw new InvalidDataException(
                            $"A property name in the object at {Format(path)} has an unpaired surrogate escape such as \\ud800; it is not valid Unicode text.");
                    }

                    if (!names.Add(name))
                    {
                        throw new InvalidDataException(
                            $"The object at {Format(path)} has the property name {Quote(name)} more than once, so it cannot be compared.");
                    }

                    path.Add(new PathSegment(name, 0));
                    CheckComparable(property.Value, path);
                    path.RemoveAt(path.Count - 1);
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    path.Add(new PathSegment(null, index++));
                    CheckComparable(item, path);
                    path.RemoveAt(path.Count - 1);
                }

                break;

            case JsonValueKind.String:
                if (JsonMarshal.GetRawUtf8Value(element).IndexOf("\\u"u8) >= 0 && !TryGetString(element))
                {
                    throw new InvalidDataException(
                        $"The string at {Format(path)} has an unpaired surrogate escape such as \\ud800; it is not valid Unicode text.");
                }

                break;
        }
    }

    private static bool TryGetName(JsonProperty property, out string name)
    {
        try
        {
            name = property.Name;
            return true;
        }
        catch (InvalidOperationException)
        {
            name = string.Empty;
            return false;
        }
    }

    private static bool TryGetString(JsonElement element)
    {
        try
        {
            _ = element.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static string Format(List<PathSegment> segments)
    {
        var path = RootPath;
        foreach (var segment in segments)
        {
            path = segment.Name is null ? IndexPath(path, segment.Index) : MemberPath(path, segment.Name);
        }

        return path;
    }

    private static string Quote(string name)
    {
        // A name in a message, quoted and escaped as JSON so that control characters stay visible.
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false)))
        {
            json.WriteStringValue(name);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>What <see cref="Classify"/> found; the first three values match <see cref="JsonDiffKind"/>.</summary>
    private enum Outcome
    {
        Added = (int)JsonDiffKind.Added,
        Removed = (int)JsonDiffKind.Removed,
        Changed = (int)JsonDiffKind.Changed,
        Equal,
        Descend,
    }

    /// <summary>One step of a path: a property name, or an array index when <see cref="Name"/> is null.</summary>
    private readonly record struct PathSegment(string? Name, int Index);

    /// <summary>
    /// Walks the children of two objects (members matched by name, in ordinal order) or two arrays (items matched by
    /// index); a child that only one side has comes back with the other side <see langword="default"/>.
    /// </summary>
    private abstract class ContainerPair(string path)
    {
        protected string Path { get; } = path;

        public static ContainerPair Create(string path, JsonElement left, JsonElement right) =>
            left.ValueKind == JsonValueKind.Object ? new ObjectPair(path, left, right) : new ArrayPair(path, left, right);

        public abstract bool MoveNext(out JsonElement left, out JsonElement right);

        /// <summary>Gets the path of the child that <see cref="MoveNext"/> returned last.</summary>
        public abstract string CurrentPath();
    }

    private sealed class ObjectPair(string path, JsonElement leftObject, JsonElement rightObject) : ContainerPair(path)
    {
        private readonly KeyValuePair<string, JsonElement>[] _left = SortedMembers(path, leftObject);
        private readonly KeyValuePair<string, JsonElement>[] _right = SortedMembers(path, rightObject);
        private int _leftIndex;
        private int _rightIndex;
        private string _currentName = string.Empty;

        public override bool MoveNext(out JsonElement left, out JsonElement right)
        {
            var hasLeft = _leftIndex < _left.Length;
            var hasRight = _rightIndex < _right.Length;
            left = default;
            right = default;
            if (!hasLeft && !hasRight)
            {
                return false;
            }

            // Negative: the next name is only on the left; positive: only on the right; zero: on both sides.
            var order = hasLeft && hasRight ? string.CompareOrdinal(_left[_leftIndex].Key, _right[_rightIndex].Key) : hasLeft ? -1 : 1;
            if (order <= 0)
            {
                (_currentName, left) = _left[_leftIndex++];
            }

            if (order >= 0)
            {
                (_currentName, right) = _right[_rightIndex++];
            }

            return true;
        }

        public override string CurrentPath() => MemberPath(Path, _currentName);

        private static KeyValuePair<string, JsonElement>[] SortedMembers(string path, JsonElement element)
        {
            var members = element.EnumerateObject().Select(property => KeyValuePair.Create(property.Name, property.Value)).ToArray();
            Array.Sort(members, static (a, b) => string.CompareOrdinal(a.Key, b.Key));
            for (var i = 1; i < members.Length; i++)
            {
                if (string.Equals(members[i - 1].Key, members[i].Key, StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        $"The object at {path} has the property name {Quote(members[i].Key)} more than once, so it cannot be compared.");
                }
            }

            return members;
        }
    }

    private sealed class ArrayPair(string path, JsonElement leftArray, JsonElement rightArray) : ContainerPair(path)
    {
        // Enumerators rather than the indexer: indexing an array of objects or arrays scans it from the start. They
        // are mutable structs, so these fields must not be readonly (MoveNext would advance a copy).
        private JsonElement.ArrayEnumerator _left = leftArray.EnumerateArray();
        private JsonElement.ArrayEnumerator _right = rightArray.EnumerateArray();
        private int _index = -1;

        public override bool MoveNext(out JsonElement left, out JsonElement right)
        {
            left = _left.MoveNext() ? _left.Current : default;
            right = _right.MoveNext() ? _right.Current : default;
            _index++;
            return left.ValueKind != JsonValueKind.Undefined || right.ValueKind != JsonValueKind.Undefined;
        }

        public override string CurrentPath() => IndexPath(Path, _index);
    }

    /// <summary>A JSON number as <c>±digits × 10^exponent</c>, with no leading or trailing zeros in the digits.</summary>
    private readonly record struct DecimalValue(bool Negative, string Digits, BigInteger Exponent)
    {
        public static DecimalValue Parse(ReadOnlySpan<byte> number)
        {
            // The grammar of RFC 8259: -? int frac? exp?, where the parser has already checked the token.
            var position = 0;
            var negative = number.Length > 0 && number[0] == '-';
            if (negative)
            {
                position++;
            }

            var integer = TakeDigits(number, ref position);
            var fraction = ReadOnlySpan<byte>.Empty;
            if (position < number.Length && number[position] == '.')
            {
                position++;
                fraction = TakeDigits(number, ref position);
            }

            BigInteger exponent = 0;
            if (position < number.Length && (number[position] | 0x20) == 'e')
            {
                position++;
                var exponentNegative = position < number.Length && number[position] == '-';
                if (position < number.Length && number[position] is (byte)'-' or (byte)'+')
                {
                    position++;
                }

                var exponentDigits = TakeDigits(number, ref position);
                if (exponentDigits.IsEmpty)
                {
                    throw NotANumber();
                }

                exponent = BigInteger.Parse(Encoding.ASCII.GetString(exponentDigits), NumberStyles.None, CultureInfo.InvariantCulture);
                if (exponentNegative)
                {
                    exponent = -exponent;
                }
            }

            if (integer.IsEmpty || position != number.Length)
            {
                throw NotANumber();
            }

            var digits = string.Concat(Encoding.ASCII.GetString(integer), Encoding.ASCII.GetString(fraction)).TrimStart('0');
            var significant = digits.TrimEnd('0');
            exponent += digits.Length - significant.Length - fraction.Length;
            return significant.Length == 0
                ? new DecimalValue(Negative: false, string.Empty, BigInteger.Zero)
                : new DecimalValue(negative, significant, exponent);
        }

        private static ReadOnlySpan<byte> TakeDigits(ReadOnlySpan<byte> number, scoped ref int position)
        {
            var start = position;
            while (position < number.Length && char.IsAsciiDigit((char)number[position]))
            {
                position++;
            }

            return number[start..position];
        }

        private static FormatException NotANumber() => new("The value is not a JSON number.");
    }
}
