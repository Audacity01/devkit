using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

/// <summary>Formatting, minifying, querying and comparing JSONC: comments and trailing commas are accepted, and kept by format.</summary>
public sealed partial class JsoncFormatTests
{
    private static readonly JsonFormatOptions s_pretty = new() { Syntax = JsonSyntax.Jsonc };

    private static Task<string> FormatAsync(string json, JsonFormatOptions? options = null) =>
        FormatAsync(Encoding.UTF8.GetBytes(json), options);

    private static async Task<string> FormatAsync(byte[] json, JsonFormatOptions? options = null)
    {
        var output = new MemoryStream();
        await JsonTools.FormatAsync(new MemoryStream(json), output, options ?? s_pretty, Ct);
        return ToText(output);
    }

    public static TheoryData<string, string> Layouts() => new()
    {
        {
            // A block comment on its own line moves to the indentation of the items, and its lines move with it.
            "{\n/*\nThe following identity settings need to be configured\nbefore the project can be successfully executed.\n*/\n"
                + "  \"AzureAd\": {\n    \"Instance\": \"https://login.microsoftonline.com/\",\n\n    \"Scopes\": \"access_as_user\"\n  },\n  \"AllowedHosts\": \"*\"\n}",
            "{\n  /*\n  The following identity settings need to be configured\n  before the project can be successfully executed.\n  */\n"
                + "  \"AzureAd\": {\n    \"Instance\": \"https://login.microsoftonline.com/\",\n    \"Scopes\": \"access_as_user\"\n  },\n  \"AllowedHosts\": \"*\"\n}\n"
        },
        {
            // Comments at the end of a line stay there, after the comma; trailing commas go.
            "{\"a\": 1, // one\n\"b\": [1, /* x */ 2,], // two\n}",
            "{\n  \"a\": 1, // one\n  \"b\": [\n    1, /* x */\n    2\n  ] // two\n}\n"
        },
        {
            "// head\n/* block */ {\"a\": 1} // tail\n// end\n",
            "// head\n/* block */\n{\n  \"a\": 1\n} // tail\n// end\n"
        },
        {
            "{\"a\": {}, \"b\": [ /* none */ ], \"c\": { // nothing\n}}",
            "{\n  \"a\": {},\n  \"b\": [ /* none */\n  ],\n  \"c\": { // nothing\n  }\n}\n"
        },
        {
            // Between a name and its value; a line comment there pushes the value to the next line.
            "{\"a\": /* c */ 1, \"b\": // d\n 2}",
            "{\n  \"a\": /* c */ 1,\n  \"b\": // d\n  2\n}\n"
        },
        {
            // A comment on its own line before a comma: the comma moves up to the item it belongs to.
            "{\n  \"a\": 1\n  // about b\n  , \"b\": 2\n  // last\n}",
            "{\n  \"a\": 1,\n  // about b\n  \"b\": 2\n  // last\n}\n"
        },
        {
            "{\r\n  \"a\": 1, // c   \r\n  \"b\": 2\r\n}\r\n",
            "{\n  \"a\": 1, // c\n  \"b\": 2\n}\n"
        },
        {
            // A line comment ends at a CR alone too, so the next comment must start a new line.
            "{\"a\": 1 // c\r// d\r}",
            "{\n  \"a\": 1 // c\n  // d\n}\n"
        },
        {
            "/* a */ 1 /* b */",
            "/* a */\n1 /* b */\n"
        },
        {
            // Moved left: only leading blanks are removed from the comment's later lines.
            "{\n        /* x\n        y\n      z */\n  \"a\": 1\n}",
            "{\n  /* x\n  y\nz */\n  \"a\": 1\n}\n"
        },
        {
            // A block comment at the end of a line is kept as written, line breaks normalised.
            "{\"a\": 1 /* x\r\n   y */}",
            "{\n  \"a\": 1 /* x\n   y */\n}\n"
        },
        {
            // Indented with tabs: lines that start with the comment's own tabs get the new indentation instead.
            "{\n\t\"a\": {\n\t\t/* one\n\t\t   two\n\n\t  three */\n\t\t\"b\": 1\n\t}\n}",
            "{\n  \"a\": {\n    /* one\n       two\n\n\t  three */\n    \"b\": 1\n  }\n}\n"
        },
        {
            "[ // items\n  1,\n  [2, // two\n  ],\n]",
            "[ // items\n  1,\n  [\n    2 // two\n  ]\n]\n"
        },
        {
            "{\"a\": [ /* only */ ], \"b\": /*1*//*2*/ 3}",
            "{\n  \"a\": [ /* only */\n  ],\n  \"b\": /*1*/ /*2*/ 3\n}\n"
        },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Format_keeps_comments_next_to_what_they_were_next_to(string input, string expected)
    {
        var formatted = await FormatAsync(input);

        formatted.ShouldBe(expected);
        (await FormatAsync(formatted)).ShouldBe(formatted, "formatting twice changes nothing");
    }

    [Theory]
    [InlineData(0, "{ // c\n// d\n\"a\": [\n1 // one\n]\n}\n")]
    [InlineData(4, "{ // c\n    // d\n    \"a\": [\n        1 // one\n    ]\n}\n")]
    public async Task Format_honours_indent_size_with_comments(int indent, string expected)
    {
        var formatted = await FormatAsync("{// c\n// d\n\"a\": [1 // one\n]}", s_pretty with { IndentSize = indent });

        formatted.ShouldBe(expected);
    }

    [Fact]
    public async Task Minify_drops_comments_and_trailing_commas()
    {
        var output = new MemoryStream();

        await JsonTools.FormatAsync(
            FromText("{\n  // c\n  \"a\": [1, 2,], /* d */\n}"), output, JsonFormatOptions.Minified with { Syntax = JsonSyntax.Jsonc }, Ct);

        ToText(output).ShouldBe("{\"a\":[1,2]}\n");
    }

    [Fact]
    public async Task Format_reads_utf16_with_a_byte_order_mark_and_writes_utf8()
    {
        var input = new MemoryStream([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("{\"a\": \"é\" // c\n}")]);
        var output = new MemoryStream();

        await JsonTools.FormatAsync(input, output, s_pretty, Ct);

        ToText(output).ShouldBe("{\n  \"a\": \"é\" // c\n}\n");
    }

    [Theory]
    [InlineData("{\"a\": \"\\ud800\" // c\n}")]
    [InlineData("{\"\\udc00\": 1 // c\n}")]
    public async Task Format_reports_an_unpaired_surrogate_escape_and_writes_nothing(string json)
    {
        var output = new MemoryStream();

        var ex = await Should.ThrowAsync<FormatException>(() => JsonTools.FormatAsync(FromText(json), output, s_pretty, Ct));

        ex.Message.ShouldBe("A string has an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.");
        output.Length.ShouldBe(0);
    }

    [Fact]
    public async Task Invalid_jsonc_is_reported_like_any_other_parse_error()
    {
        var ex = await Should.ThrowAsync<JsonException>(() => FormatAsync("{\"a\": 1 /* open"));

        JsonValidationResult.FromException(ex, JsonSyntax.Jsonc).Describe()
            .ShouldBe("invalid JSONC at line 1, position 9: Expected end of comment, but instead reached end of data.");
    }

    [Fact]
    public async Task Query_and_diff_read_jsonc()
    {
        var output = new MemoryStream();
        var count = await JsonTools.QueryAsync(
            FromText("{\"a\": [1, 2,], // c\n}"), output, JsonPath.Parse("$.a[-1]"), new JsonQueryOptions { Syntax = JsonSyntax.Jsonc }, Ct);
        using var left = await JsonDiff.ReadDocumentAsync(FromText("{\"a\": 1, /* c */}"), JsonSyntax.Jsonc, Ct);
        using var right = await JsonDiff.ReadDocumentAsync(FromText("{\"a\": 1}"), Ct);

        count.ShouldBe(1);
        ToText(output).ShouldBe("2\n");
        JsonDiff.Compare(left.RootElement, right.RootElement, Ct).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Without_comments_format_writes_exactly_what_the_json_formatter_writes(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < 200; i++)
        {
            var json = new RandomJsonc(random, comments: false).Document();
            var indent = random.Next(3) * 2;

            var strict = await FormatAsync(json, JsonFormatOptions.Pretty with { IndentSize = indent });
            var jsonc = await FormatAsync(json, s_pretty with { IndentSize = indent });

            jsonc.ShouldBe(strict, json);
        }
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public async Task With_comments_format_keeps_every_comment_in_order_and_the_same_document(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < 200; i++)
        {
            var generator = new RandomJsonc(random, comments: true);
            var json = generator.Document();

            var formatted = await FormatAsync(json);

            CommentIds(formatted).ShouldBe(CommentIds(json), json);
            (await FormatAsync(formatted)).ShouldBe(formatted, $"idempotent for {json}");
            var minifiedBefore = await FormatAsync(json, JsonFormatOptions.Minified with { Syntax = JsonSyntax.Jsonc });
            var minifiedAfter = await FormatAsync(formatted, JsonFormatOptions.Minified with { Syntax = JsonSyntax.Jsonc });
            minifiedAfter.ShouldBe(minifiedBefore, json);
        }
    }

    private static List<string> CommentIds(string json) => [.. CommentId().Matches(json).Select(match => match.Value)];

    [GeneratedRegex(@"c\d+")]
    private static partial Regex CommentId();

    /// <summary>Random JSON, optionally with comments (each with a unique "c123" id) and trailing commas.</summary>
    private sealed class RandomJsonc(Random random, bool comments)
    {
        private static readonly string[] s_strings =
        [
            "plain", "café", "日本 ☕", "😀", "tab\\tnew\\nline", "quote\\\"back\\\\slash", "\\/", "<b>&amp;</b> + 'q'",
            "\\u00e9\\u0001", "\\ud83d\\ude00", "\\u2028", "", "a b", "Logging:LogLevel", "https://x//y /* z */",
        ];

        private static readonly string[] s_numbers = ["0", "-0", "1.50", "1e400", "-12.5E-3", "9007199254740993", "42"];

        private readonly StringBuilder _text = new();
        private int _nextId;

        public string Document()
        {
            Gap();
            Value(0);
            Gap();
            return _text.ToString();
        }

        private void Value(int depth)
        {
            switch (random.Next(depth > 3 ? 4 : 7))
            {
                case 0:
                    _text.Append(s_numbers[random.Next(s_numbers.Length)]);
                    break;
                case 1:
                    _text.Append('"').Append(s_strings[random.Next(s_strings.Length)]).Append('"');
                    break;
                case 2:
                    _text.Append(random.Next(3) switch { 0 => "true", 1 => "false", _ => "null" });
                    break;
                case 3 or 4:
                    Container(depth, '{', '}', member: true);
                    break;
                default:
                    Container(depth, '[', ']', member: false);
                    break;
            }
        }

        private void Container(int depth, char open, char close, bool member)
        {
            _text.Append(open);
            var count = random.Next(4);
            for (var i = 0; i < count; i++)
            {
                Gap();
                if (member)
                {
                    _text.Append('"').Append(s_strings[random.Next(s_strings.Length)]).Append(i).Append('"');
                    _text.Append(random.Next(2) == 0 ? ":" : " : "); // no comment between a name and its colon
                    Gap();
                }

                Value(depth + 1);
                Gap();
                if (i < count - 1 || (comments && random.Next(4) == 0))
                {
                    _text.Append(',');
                }
            }

            Gap();
            _text.Append(close);
        }

        private void Gap()
        {
            var choice = random.Next(comments ? 9 : 4);
            _text.Append(choice switch
            {
                0 => string.Empty,
                1 => " ",
                2 => "\n  ",
                3 => "\r\n",
                4 => $" // c{_nextId++} \n",
                5 => $" /* c{_nextId++} */ ",
                6 => $"\n/* c{_nextId++}\n  more\n*/\n",
                7 => $"\n    // c{_nextId++}\r",
                _ => $"/*c{_nextId++}*//*c{_nextId++}*/",
            });
        }
    }
}
