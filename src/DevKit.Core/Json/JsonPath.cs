using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>
/// A JSONPath query in the subset of RFC 9535 that <c>devkit json query</c> supports: the root <c>$</c>, member names
/// as <c>.name</c> or <c>['name']</c> (with JSON-style escapes), array indexes as <c>[0]</c> or <c>[-1]</c> (counted
/// from the end), the wildcard <c>.*</c> or <c>[*]</c>, and the descendant segment <c>..</c> before any of them.
/// Filters, slices and selector lists are not supported.
/// </summary>
/// <remarks>
/// Values come out in document order, and the descendant segment visits a value before the values inside it. When an
/// object has a member name twice, a name selector picks the last one (as <see cref="JsonElement.GetProperty(string)"/>
/// and JavaScript do), while a wildcard yields both values.
/// </remarks>
public sealed class JsonPath
{
    /// <summary>The largest index magnitude RFC 9535 allows: 2^53 - 1, the I-JSON integer range.</summary>
    public const long MaxIndex = 9_007_199_254_740_991;

    private readonly Segment[] _segments;

    private JsonPath(string text, Segment[] segments)
    {
        Text = text;
        _segments = segments;
    }

    /// <summary>Gets the query as it was written.</summary>
    public string Text { get; }

    /// <summary>Parses a JSONPath query such as <c>$.store.book[0].title</c> or <c>$..author</c>.</summary>
    /// <param name="text">The query; it starts with <c>$</c>.</param>
    /// <exception cref="JsonPathException">The query is not valid; the exception gives the column of the problem.</exception>
    public static JsonPath Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Parser(text).ParseQuery();
    }

    /// <summary>
    /// Evaluates the query against <paramref name="root"/> lazily: values are found as the result is enumerated, so
    /// stopping early (as <see cref="Enumerable.First{TSource}(IEnumerable{TSource})"/> does) skips the rest of the
    /// search.
    /// </summary>
    /// <param name="root">The root value of a document that stays undisposed while the result is enumerated.</param>
    /// <param name="cancellationToken">Checked at every value the search visits, including those that do not match.</param>
    /// <returns>The selected values, in document order.</returns>
    /// <exception cref="OperationCanceledException">The search was cancelled while the result was enumerated.</exception>
    public IEnumerable<JsonElement> Select(JsonElement root, CancellationToken cancellationToken = default)
    {
        if (_segments.Length == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return root;
            yield break;
        }

        // A depth-first walk with one enumerator per segment: the top one yields what segment k selects from the
        // current value of segment k - 1. An explicit stack, rather than one nested iterator per segment, keeps the
        // call stack flat however long the path is; nested iterators overflow it on a path with a few thousand steps.
        var pending = new Stack<IEnumerator<JsonElement>>();
        pending.Push(_segments[0].Select(root, cancellationToken).GetEnumerator());
        try
        {
            while (pending.TryPeek(out var values))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!values.MoveNext())
                {
                    pending.Pop().Dispose();
                }
                else if (pending.Count == _segments.Length)
                {
                    yield return values.Current;
                }
                else
                {
                    pending.Push(_segments[pending.Count].Select(values.Current, cancellationToken).GetEnumerator());
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var values))
            {
                values.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public override string ToString() => Text;

    private static IEnumerable<JsonElement> Children(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Select(member => member.Value),
        JsonValueKind.Array => value.EnumerateArray(),
        _ => [],
    };

    /// <summary>Yields <paramref name="value"/> and then every value nested in it, depth first, in document order.</summary>
    private static IEnumerable<JsonElement> SelfAndDescendants(JsonElement value, CancellationToken cancellationToken)
    {
        yield return value;

        // An explicit stack rather than nested iterators keeps each step O(1) however deep the document is.
        var pending = new Stack<IEnumerator<JsonElement>>();
        pending.Push(Children(value).GetEnumerator());
        try
        {
            while (pending.TryPeek(out var children))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!children.MoveNext())
                {
                    pending.Pop().Dispose();
                    continue;
                }

                var child = children.Current;
                yield return child;
                if (child.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    pending.Push(Children(child).GetEnumerator());
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var children))
            {
                children.Dispose();
            }
        }
    }

    private enum SelectorKind
    {
        Name,
        Index,
        Wildcard,
    }

    /// <summary>
    /// One step of a query: a selector applied to the current value or, for a descendant segment (<c>..</c>), to the
    /// current value and every value nested in it.
    /// </summary>
    private sealed class Segment(SelectorKind kind, bool descendant, string name = "", long index = 0)
    {
        public SelectorKind Kind => kind;

        public IEnumerable<JsonElement> Select(JsonElement value, CancellationToken cancellationToken) => descendant
            ? SelfAndDescendants(value, cancellationToken).SelectMany(ApplySelector)
            : ApplySelector(value);

        private IEnumerable<JsonElement> ApplySelector(JsonElement value) => kind switch
        {
            SelectorKind.Name => SelectMember(value),
            SelectorKind.Index => SelectElement(value),
            _ => Children(value),
        };

        private IEnumerable<JsonElement> SelectMember(JsonElement value) =>
            value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member) ? [member] : [];

        private IEnumerable<JsonElement> SelectElement(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var length = value.GetArrayLength();
            var position = index >= 0 ? index : length + index;
            return position >= 0 && position < length ? [value[(int)position]] : [];
        }
    }

    /// <summary>A recursive-descent parser for the supported grammar; every error names the 1-based column.</summary>
    private sealed class Parser(string text)
    {
        private const string BracketNameHint = "names with other characters go in brackets and quotes, as in ['content-type']";
        private const string OtherEscapes = @"\\, \/, \b, \f, \n, \r, \t or \uXXXX";

        private int _position;

        public JsonPath ParseQuery()
        {
            if (text.Length == 0)
            {
                throw Error(0, "the path is empty; a path starts with $, the root, as in $.name");
            }

            if (text[0] != '$')
            {
                throw Error(0, text[0] is '.' or '['
                    ? $"a path starts with $, the root, as in ${text}"
                    : "a path starts with $, the root, as in $.name");
            }

            _position = 1;
            var segments = new List<Segment>();
            while (_position < text.Length)
            {
                var c = text[_position];
                if (c == '.' && Peek(1) == '.')
                {
                    _position += 2;
                    segments.Add(ParseDescendant());
                }
                else if (c == '.')
                {
                    _position++;
                    segments.Add(ParseDotSelector());
                }
                else if (c == '[')
                {
                    segments.Add(ParseBracket(descendant: false));
                }
                else
                {
                    // After ".content" in "$.content-type", the likely mistake is a name that needs brackets.
                    var afterDotName = segments.Count > 0 && segments[^1].Kind == SelectorKind.Name && text[_position - 1] != ']';
                    throw Error(_position, afterDotName && !char.IsWhiteSpace(c)
                        ? $"expected . or [ to start the next step, found {DescribeAt(_position)}; {BracketNameHint}"
                        : $"expected . or [ to start the next step, found {DescribeAt(_position)}");
                }
            }

            return new JsonPath(text, [.. segments]);
        }

        private Segment ParseDotSelector()
        {
            if (_position == text.Length)
            {
                throw Error(_position, "expected a member name or * after '.'");
            }

            var c = text[_position];
            if (c == '*')
            {
                _position++;
                return new Segment(SelectorKind.Wildcard, descendant: false);
            }

            if (IsNameFirst(c))
            {
                return new Segment(SelectorKind.Name, descendant: false, name: ReadShorthandName());
            }

            var found = $"expected a member name or * after '.', found {DescribeAt(_position)}";
            throw Error(_position, c switch
            {
                _ when char.IsAsciiDigit(c) => $"{found}; an array index goes in brackets, as in [0]",
                '[' => $"{found}; leave out the '.' before '['",
                '\'' or '"' => $"{found}; a quoted name goes in brackets, as in ['name']",
                _ when char.IsWhiteSpace(c) => found,
                _ => $"{found}; {BracketNameHint}",
            });
        }

        private Segment ParseDescendant()
        {
            if (_position == text.Length)
            {
                throw Error(_position, "expected a member name, * or [ after '..'");
            }

            var c = text[_position];
            if (c == '*')
            {
                _position++;
                return new Segment(SelectorKind.Wildcard, descendant: true);
            }

            if (c == '[')
            {
                return ParseBracket(descendant: true);
            }

            if (IsNameFirst(c))
            {
                return new Segment(SelectorKind.Name, descendant: true, name: ReadShorthandName());
            }

            var found = $"expected a member name, * or [ after '..', found {DescribeAt(_position)}";
            throw Error(_position, c switch
            {
                _ when char.IsAsciiDigit(c) => $"{found}; an array index goes in brackets, as in ..[0]",
                '\'' or '"' => $"{found}; a quoted name goes in brackets, as in ..['name']",
                _ => found,
            });
        }

        private string ReadShorthandName()
        {
            var start = _position;
            while (_position < text.Length && (IsNameFirst(text[_position]) || char.IsAsciiDigit(text[_position])))
            {
                SkipCharacter();
            }

            return text[start.._position];
        }

        private Segment ParseBracket(bool descendant)
        {
            var open = _position;
            _position++;
            SkipBlanks();
            if (_position == text.Length)
            {
                throw Error(_position, "expected a name in quotes, an index or * after '['");
            }

            var c = text[_position];
            Segment segment;
            if (c is '\'' or '"')
            {
                segment = new Segment(SelectorKind.Name, descendant, name: ReadQuotedName());
            }
            else if (c == '*')
            {
                _position++;
                segment = new Segment(SelectorKind.Wildcard, descendant);
            }
            else if (c == '-' || char.IsAsciiDigit(c))
            {
                segment = new Segment(SelectorKind.Index, descendant, index: ReadIndex());
            }
            else
            {
                throw Error(_position, c switch
                {
                    ']' => "empty brackets; expected a name in quotes, an index or *",
                    '?' => "filter expressions ([?...]) are not supported",
                    ':' => "array slices ([start:end]) are not supported",
                    _ => $"expected a name in quotes, an index or * after '[', found {DescribeAt(_position)}; names go in quotes, as in ['name']",
                });
            }

            SkipBlanks();
            if (_position == text.Length)
            {
                throw Error(_position, $"expected ']' to close the '[' at column {Column(open)}");
            }

            c = text[_position];
            if (c == ']')
            {
                _position++;
                return segment;
            }

            throw Error(_position, c switch
            {
                ',' => "selector lists such as [0,1] are not supported; use one selector per pair of brackets",
                ':' => "array slices ([start:end]) are not supported",
                _ => $"expected ']', found {DescribeAt(_position)}",
            });
        }

        /// <summary>Reads an integer index: no leading zeros, no <c>-0</c>, at most <see cref="MaxIndex"/> either way.</summary>
        private long ReadIndex()
        {
            var start = _position;
            var negative = text[_position] == '-';
            if (negative)
            {
                _position++;
                if (_position == text.Length || !char.IsAsciiDigit(text[_position]))
                {
                    throw Error(_position, "expected a digit after '-'");
                }
            }

            var digitsStart = _position;
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
            {
                _position++;
            }

            var digits = text.AsSpan(digitsStart, _position - digitsStart);
            if (digits is ['0', _, ..])
            {
                throw Error(start, "an index has no leading zeros");
            }

            if (negative && digits is ['0'])
            {
                throw Error(start, "-0 is not an index; use 0 for the first element or -1 for the last");
            }

            // 16 digits always fit in a long; anything longer is out of range anyway.
            var magnitude = digits.Length <= 16 ? long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) : long.MaxValue;
            if (magnitude > MaxIndex)
            {
                throw Error(start, $"the index is out of range; it must be from -{MaxIndex} to {MaxIndex}");
            }

            return negative ? -magnitude : magnitude;
        }

        /// <summary>Reads a name in single or double quotes, with the escapes of RFC 9535 section 2.3.1.1.</summary>
        private string ReadQuotedName()
        {
            var open = _position;
            var quote = text[_position++];
            var name = new StringBuilder();
            while (true)
            {
                if (_position == text.Length)
                {
                    throw Error(_position, $"expected a closing {quote} for the name that starts at column {Column(open)}");
                }

                var c = text[_position];
                if (c == quote)
                {
                    _position++;
                    return name.ToString();
                }

                if (c == '\\')
                {
                    ReadEscape(name, quote, open);
                }
                else if (c < ' ')
                {
                    throw Error(_position, $"{DescribeAt(_position)} must be escaped in a quoted name, as \\u{(int)c:X4}");
                }
                else
                {
                    var start = _position;
                    SkipCharacter();
                    name.Append(text, start, _position - start);
                }
            }
        }

        private void ReadEscape(StringBuilder name, char quote, int open)
        {
            var backslash = _position++;
            if (_position == text.Length)
            {
                throw Error(_position, $"expected a closing {quote} for the name that starts at column {Column(open)}");
            }

            var c = text[_position++];
            switch (c)
            {
                case '\\' or '/':
                case '\'' when quote == '\'':
                case '"' when quote == '"':
                    name.Append(c);
                    break;
                case '\'' or '"':
                    // RFC 9535 lets each kind of quote escape only itself, so a path that works here works elsewhere.
                    throw Error(
                        backslash,
                        $"\\{c} is not an escape between {(quote == '\'' ? "single" : "double")} quotes; write {c} without the backslash");
                case 'b':
                    name.Append('\b');
                    break;
                case 'f':
                    name.Append('\f');
                    break;
                case 'n':
                    name.Append('\n');
                    break;
                case 'r':
                    name.Append('\r');
                    break;
                case 't':
                    name.Append('\t');
                    break;
                case 'u':
                    ReadUnicodeEscape(name, backslash);
                    break;
                default:
                    throw Error(backslash, $"invalid escape \\{c}; use \\{quote}, {OtherEscapes}");
            }
        }

        /// <summary>
        /// Reads the four hex digits of a <c>\u</c> escape (<see cref="_position"/> is just past the <c>u</c>) and, for
        /// the first half of a surrogate pair, the <c>\uXXXX</c> escape of the second half that must follow it.
        /// </summary>
        private void ReadUnicodeEscape(StringBuilder name, int backslash)
        {
            if (!TryParseHex4(_position, out var unit))
            {
                throw Error(backslash, "\\u must be followed by four hex digits");
            }

            _position += 4;
            if (char.IsLowSurrogate(unit))
            {
                throw Error(backslash, $"\\u{(int)unit:X4} is the second half of a surrogate pair, but no first half (\\uD800 to \\uDBFF) comes before it");
            }

            name.Append(unit);
            if (!char.IsHighSurrogate(unit))
            {
                return;
            }

            if (!(Peek(0) == '\\' && Peek(1) == 'u' && TryParseHex4(_position + 2, out var low) && char.IsLowSurrogate(low)))
            {
                throw Error(backslash, $"\\u{(int)unit:X4} is the first half of a surrogate pair, so the second half (\\uDC00 to \\uDFFF) must follow it");
            }

            name.Append(low);
            _position += 6;
        }

        private bool TryParseHex4(int start, out char unit)
        {
            unit = '\0';
            if (start + 4 > text.Length
                || !ushort.TryParse(text.AsSpan(start, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            unit = (char)value;
            return true;
        }

        /// <summary>Moves past one character, or a whole surrogate pair; an unpaired surrogate is an error.</summary>
        private void SkipCharacter()
        {
            if (char.IsHighSurrogate(text[_position]) && char.IsLowSurrogate(Peek(1)))
            {
                _position += 2;
            }
            else if (char.IsSurrogate(text[_position]))
            {
                throw Error(_position, "the path is not valid Unicode text: it has an unpaired surrogate");
            }
            else
            {
                _position++;
            }
        }

        private void SkipBlanks()
        {
            while (_position < text.Length && text[_position] is ' ' or '\t' or '\n' or '\r')
            {
                _position++;
            }
        }

        private char Peek(int offset) => _position + offset < text.Length ? text[_position + offset] : '\0';

        /// <summary>
        /// Gets whether <paramref name="c"/> can start a member name after a dot: an ASCII letter, <c>_</c> or any
        /// non-ASCII character (RFC 9535 <c>name-first</c>). Digits may follow the first character.
        /// </summary>
        private static bool IsNameFirst(char c) => char.IsAsciiLetter(c) || c == '_' || c >= '\u0080';

        /// <summary>
        /// Names the character at <paramref name="index"/> for an error message. A surrogate pair is one character, and
        /// one that would not show in the message (a control, space or format character) is given as its code point.
        /// </summary>
        private string DescribeAt(int index)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out _) != OperationStatus.Done)
            {
                return $"U+{(int)text[index]:X4}";
            }

            return rune.Value switch
            {
                ' ' => "a space",
                '\'' => "a quote (')",
                '"' => "a quote (\")",
                _ when Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format
                    => $"U+{rune.Value:X4}",
                _ => $"'{rune}'",
            };
        }

        /// <summary>Gets the 1-based column of <paramref name="index"/>, counting a surrogate pair as one character.</summary>
        private int Column(int index)
        {
            var column = 1;
            foreach (var _ in text.AsSpan(0, index).EnumerateRunes())
            {
                column++;
            }

            return column;
        }

        private JsonPathException Error(int index, string reason) => new(text, Column(index), reason);
    }
}

/// <summary>A JSONPath query is not valid; <see cref="Column"/> says where.</summary>
public sealed class JsonPathException : FormatException
{
    /// <summary>Creates an exception without a message.</summary>
    public JsonPathException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public JsonPathException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    public JsonPathException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an exception for the problem <paramref name="reason"/> at <paramref name="column"/> of <paramref name="path"/>.</summary>
    /// <param name="path">The query text.</param>
    /// <param name="column">The 1-based column of the problem; one past the end when the query ends too soon.</param>
    /// <param name="reason">What is wrong there, starting in lower case.</param>
    public JsonPathException(string path, int column, string reason)
        : base($"Invalid JSONPath at column {column}: {reason}")
    {
        Path = path;
        Column = column;
        Reason = reason;
    }

    /// <summary>Gets the query text, when known.</summary>
    public string? Path { get; }

    /// <summary>Gets the 1-based column of the problem, counting a surrogate pair as one character; 0 when unknown.</summary>
    public int Column { get; }

    /// <summary>Gets what is wrong at <see cref="Column"/>, when known.</summary>
    public string? Reason { get; }
}
