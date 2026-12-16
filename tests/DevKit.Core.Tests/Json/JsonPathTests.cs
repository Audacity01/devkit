using System.Buffers;
using System.Text;
using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsonPathTests
{
    // The example document of RFC 9535, section 1.5.
    private const string Store = """
        {
          "store": {
            "book": [
              { "category": "reference", "author": "Nigel Rees", "title": "Sayings of the Century", "price": 8.95 },
              { "category": "fiction", "author": "Evelyn Waugh", "title": "Sword of Honour", "price": 12.99 },
              { "category": "fiction", "author": "Herman Melville", "title": "Moby Dick", "isbn": "0-553-21311-3", "price": 8.99 },
              { "category": "fiction", "author": "J. R. R. Tolkien", "title": "The Lord of the Rings", "isbn": "0-395-19395-8", "price": 22.99 }
            ],
            "bicycle": { "color": "red", "price": 399 }
          }
        }
        """;

    // Member names that need brackets, quotes or escapes.
    private const string Names = """
        {
          "it's": 1, "say \"hi\"": 2, "a\\b": 3, "a/b": 4, "\b\f\n\r\t": 5, "é": 6, "😀": 7, "": 8,
          "a.b": 9, "0": 10, "content-type": 11, "café": 12, "_x1": 13, " ": 14, "A": 15
        }
        """;

    [Theory]
    [InlineData("$.store.book[*].author", "\"Nigel Rees\"|\"Evelyn Waugh\"|\"Herman Melville\"|\"J. R. R. Tolkien\"")]
    [InlineData("$..author", "\"Nigel Rees\"|\"Evelyn Waugh\"|\"Herman Melville\"|\"J. R. R. Tolkien\"")]
    [InlineData("$.store..price", "8.95|12.99|8.99|22.99|399")]
    [InlineData("$..book[2].author", "\"Herman Melville\"")]
    [InlineData("$..book[2].publisher", "")]
    [InlineData("$..book[-1].title", "\"The Lord of the Rings\"")]
    [InlineData("$..book[*].isbn", "\"0-553-21311-3\"|\"0-395-19395-8\"")]
    [InlineData("$.store.bicycle", """{"color":"red","price":399}""")]
    [InlineData("$['store']['bicycle']['color']", "\"red\"")]
    [InlineData("""$["store"]["bicycle"]["color"]""", "\"red\"")]
    [InlineData("$.store.*.color", "\"red\"")]
    [InlineData("$..[0].title", "\"Sayings of the Century\"")]
    [InlineData("$.store.book[1]['title']", "\"Sword of Honour\"")]
    public void Selects_the_rfc_9535_examples(string path, string expected)
    {
        Select(Store, path).ShouldBe(Split(expected));
    }

    [Fact]
    public void Root_selects_the_whole_document()
    {
        Select("""{ "a" : [ 1, 2 ] }""", "$").ShouldBe(["""{"a":[1,2]}"""]);
    }

    [Fact]
    public void Descendant_wildcard_selects_every_member_and_element_each_node_before_its_children()
    {
        var all = Select(Store, "$..*");

        // The children of each value in turn: the root's, then the store's, then the book array's, and so on.
        all.Length.ShouldBe(27);
        all[0].ShouldStartWith("""{"book":""");
        all[1].ShouldStartWith("""[{"category":"reference",""");
        all[2].ShouldBe("""{"color":"red","price":399}""");
        all[3].ShouldContain("Nigel Rees");
        all[6].ShouldContain("Tolkien");
        all[7..11].ShouldBe(["\"reference\"", "\"Nigel Rees\"", "\"Sayings of the Century\"", "8.95"]);
        all[^2..].ShouldBe(["\"red\"", "399"]);
    }

    [Theory]
    [InlineData("$[0]", "10")]
    [InlineData("$[2]", "30")]
    [InlineData("$[3]", "")]
    [InlineData("$[-1]", "30")]
    [InlineData("$[-3]", "10")]
    [InlineData("$[-4]", "")]
    [InlineData("$[9007199254740991]", "")]
    [InlineData("$[-9007199254740991]", "")]
    [InlineData("$[*]", "10|20|30")]
    [InlineData("$.*", "10|20|30")]
    [InlineData("$[ 1 ]", "20")]
    [InlineData("$[\t-1\r\n]", "30")]
    [InlineData("$[ * ]", "10|20|30")]
    public void Indexes_count_from_the_start_or_from_the_end(string path, string expected)
    {
        Select("[10, 20, 30]", path).ShouldBe(Split(expected));
    }

    [Theory]
    [InlineData("[1, 2]", "$.a")]
    [InlineData("[1, 2]", "$['0']")]
    [InlineData("""{"0": 1}""", "$[0]")]
    [InlineData("42", "$.*")]
    [InlineData("\"text\"", "$[0]")]
    [InlineData("42", "$..a")]
    [InlineData("""{"a": 1}""", "$.a.b")]
    [InlineData("""{"a": null}""", "$.a[0]")]
    [InlineData("[]", "$[*]")]
    [InlineData("{}", "$.*")]
    [InlineData("{}", "$..*")]
    [InlineData("""{"A": 1}""", "$.a")]
    public void Selectors_that_do_not_apply_select_nothing(string json, string path)
    {
        Select(json, path).ShouldBeEmpty();
    }

    [Fact]
    public void Null_and_falsy_values_are_matches()
    {
        Select("""{"a": null, "b": false, "c": 0, "d": "", "e": [], "f": {}}""", "$.*")
            .ShouldBe(["null", "false", "0", "\"\"", "[]", "{}"]);
    }

    [Fact]
    public void Wildcard_keeps_document_order_for_members_and_elements()
    {
        Select("""{"z": 1, "a": [2, 3], "m": {"k": 4}}""", "$.*").ShouldBe(["1", "[2,3]", """{"k":4}"""]);
    }

    [Fact]
    public void Descendant_name_finds_matches_at_every_depth_outer_ones_first()
    {
        Select("""{"a": {"a": 1}, "b": [{"a": 2}, [{"c": {"a": 3}}]]}""", "$..a")
            .ShouldBe(["""{"a":1}""", "1", "2", "3"]);
    }

    [Theory]
    [InlineData("$..[1]", "[3,[4,5]]|2|[4,5]|5")]
    [InlineData("$..[-1]", "[3,[4,5]]|2|[4,5]|5")]
    [InlineData("$..[*]", "[1,2]|[3,[4,5]]|1|2|3|[4,5]|4|5")]
    [InlineData("$[1]..[0]", "3|4")]
    public void Descendant_segment_takes_any_selector(string path, string expected)
    {
        Select("[[1, 2], [3, [4, 5]]]", path).ShouldBe(Split(expected));
    }

    [Fact]
    public void Descendant_bracket_name_matches_like_the_shorthand()
    {
        const string Json = """{"x": {"content-type": "a"}, "y": [{"content-type": "b"}]}""";

        Select(Json, "$..['content-type']").ShouldBe(["\"a\"", "\"b\""]);
    }

    [Fact]
    public void A_name_that_appears_twice_selects_the_last_value_but_the_wildcard_sees_both()
    {
        Select("""{"a": 1, "a": 2}""", "$.a").ShouldBe(["2"]);
        Select("""{"a": 1, "a": 2}""", "$.*").ShouldBe(["1", "2"]);
    }

    [Fact]
    public void Member_names_in_the_document_are_compared_after_unescaping()
    {
        Select("""{"ab": 1, "café": 2}""", "$.ab").ShouldBe(["1"]);
        Select("""{"ab": 1, "café": 2}""", "$.café").ShouldBe(["2"]);
    }

    [Theory]
    [InlineData("$['it\\'s']", "1")]
    [InlineData("$[\"it's\"]", "1")]
    [InlineData("$[\"say \\\"hi\\\"\"]", "2")]
    [InlineData("$['say \"hi\"']", "2")]
    [InlineData("$['a\\\\b']", "3")]
    [InlineData("$['a/b']", "4")]
    [InlineData("$['a\\/b']", "4")]
    [InlineData("$['\\b\\f\\n\\r\\t']", "5")]
    [InlineData("$['\\u00e9']", "6")]
    [InlineData("$['\\u00E9']", "6")]
    [InlineData("$.é", "6")]
    [InlineData("$['\\uD83D\\uDE00']", "7")]
    [InlineData("$['😀']", "7")]
    [InlineData("$.😀", "7")]
    [InlineData("$['']", "8")]
    [InlineData("$[\"\"]", "8")]
    [InlineData("$['a.b']", "9")]
    [InlineData("$['0']", "10")]
    [InlineData("$['content-type']", "11")]
    [InlineData("$.café", "12")]
    [InlineData("$._x1", "13")]
    [InlineData("$[' ']", "14")]
    [InlineData("$.A", "15")]
    [InlineData("$['\\u0041']", "15")]
    public void Names_can_be_written_with_brackets_quotes_and_escapes(string path, string expected)
    {
        Select(Names, path).ShouldBe([expected]);
    }

    [Theory]
    [InlineData("$.a1_b2", "1")]
    [InlineData("$._", "2")]
    [InlineData("$.日本", "3")]
    [InlineData("$.ß2", "4")]
    public void Shorthand_names_take_letters_digits_underscores_and_any_non_ascii_character(string path, string expected)
    {
        Select("""{"a1_b2": 1, "_": 2, "日本": 3, "ß2": 4}""", path).ShouldBe([expected]);
    }

    [Fact]
    public void Select_does_nothing_until_the_result_is_enumerated()
    {
        var document = JsonDocument.Parse("[1, [2]]");
        var root = document.RootElement;
        document.Dispose();

        var matches = JsonPath.Parse("$..*").Select(root, Ct);

        Should.Throw<ObjectDisposedException>(() => matches.ToList());
    }

    [Fact]
    public void The_result_can_be_enumerated_more_than_once()
    {
        using var document = JsonDocument.Parse("[1, [2, [3]]]");

        var matches = JsonPath.Parse("$..*").Select(document.RootElement, Ct);

        matches.First().GetRawText().ShouldBe("1");
        matches.Count().ShouldBe(5);
        matches.Count().ShouldBe(5);
    }

    [Fact]
    public void A_path_with_many_steps_does_not_overflow_the_stack()
    {
        // One nested iterator per step overflowed the call stack, and so crashed the process, after a few thousand
        // steps, whether or not anything matched.
        using var shallow = JsonDocument.Parse("""{"a": [1]}""");
        var nothing = JsonPath.Parse("$" + string.Concat(Enumerable.Repeat("..a", 100_000))).Select(shallow.RootElement, Ct);

        nothing.ShouldBeEmpty();

        // A match at the end of a long path. JsonDocument is slow to parse very deep nesting, hence 10,000 levels.
        const int Depth = 10_000;
        using var deep = JsonDocument.Parse(
            new string('[', Depth) + "1" + new string(']', Depth), new JsonDocumentOptions { MaxDepth = Depth + 1 });
        var deepest = JsonPath.Parse("$" + string.Concat(Enumerable.Repeat("[0]", Depth))).Select(deep.RootElement, Ct);

        deepest.Select(value => value.GetRawText()).ShouldBe(["1"]);
    }

    [Fact]
    public void A_cancelled_token_stops_the_search_even_before_a_match()
    {
        using var document = JsonDocument.Parse("[[1, 2], [3, [4]]]");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        foreach (var path in new[] { "$..missing", "$" })
        {
            var matches = JsonPath.Parse(path).Select(document.RootElement, cancelled.Token);

            Should.Throw<OperationCanceledException>(() => matches.ToList());
        }
    }

    [Fact]
    public void Cancelling_between_matches_stops_the_search()
    {
        using var document = JsonDocument.Parse("[1, [2, [3]]]");
        using var cancellation = new CancellationTokenSource();
        using var matches = JsonPath.Parse("$..*").Select(document.RootElement, cancellation.Token).GetEnumerator();

        matches.MoveNext().ShouldBeTrue();
        cancellation.Cancel();

        Should.Throw<OperationCanceledException>(() => matches.MoveNext());
    }

    [Fact]
    public void Text_and_ToString_return_the_query_as_written()
    {
        var path = JsonPath.Parse("$..book[ -1 ]['title']");

        path.Text.ShouldBe("$..book[ -1 ]['title']");
        path.ToString().ShouldBe("$..book[ -1 ]['title']");
    }

    [Fact]
    public void Parse_rejects_null()
    {
        Should.Throw<ArgumentNullException>(() => JsonPath.Parse(null!));
    }

    [Theory]
    [InlineData("", 1, "the path is empty; a path starts with $, the root, as in $.name")]
    [InlineData("a", 1, "a path starts with $, the root, as in $.name")]
    [InlineData(".a", 1, "a path starts with $, the root, as in $.a")]
    [InlineData("[0]", 1, "a path starts with $, the root, as in $[0]")]
    [InlineData("$.", 3, "expected a member name or * after '.'")]
    [InlineData("$.1", 3, "expected a member name or * after '.', found '1'; an array index goes in brackets, as in [0]")]
    [InlineData("$.[0]", 3, "expected a member name or * after '.', found '['; leave out the '.' before '['")]
    [InlineData("$.'a'", 3, "expected a member name or * after '.', found a quote ('); a quoted name goes in brackets, as in ['name']")]
    [InlineData("$.\"a\"", 3, "expected a member name or * after '.', found a quote (\"); a quoted name goes in brackets, as in ['name']")]
    [InlineData("$.-a", 3, "expected a member name or * after '.', found '-'; names with other characters go in brackets and quotes, as in ['content-type']")]
    [InlineData("$. a", 3, "expected a member name or * after '.', found a space")]
    [InlineData("$.a-b", 4, "expected . or [ to start the next step, found '-'; names with other characters go in brackets and quotes, as in ['content-type']")]
    [InlineData("$..a-b", 5, "expected . or [ to start the next step, found '-'; names with other characters go in brackets and quotes, as in ['content-type']")]
    [InlineData("$.a b", 4, "expected . or [ to start the next step, found a space")]
    [InlineData("$.a\tb", 4, "expected . or [ to start the next step, found U+0009")]
    [InlineData("$a", 2, "expected . or [ to start the next step, found 'a'")]
    [InlineData("$['a']x", 7, "expected . or [ to start the next step, found 'x'")]
    [InlineData("$[0]-1", 5, "expected . or [ to start the next step, found '-'")]
    [InlineData("$.*x", 4, "expected . or [ to start the next step, found 'x'")]
    [InlineData("$..", 4, "expected a member name, * or [ after '..'")]
    [InlineData("$...a", 4, "expected a member name, * or [ after '..', found '.'")]
    [InlineData("$..1", 4, "expected a member name, * or [ after '..', found '1'; an array index goes in brackets, as in ..[0]")]
    [InlineData("$..'a'", 4, "expected a member name, * or [ after '..', found a quote ('); a quoted name goes in brackets, as in ..['name']")]
    [InlineData("$[", 3, "expected a name in quotes, an index or * after '['")]
    [InlineData("$[ ", 4, "expected a name in quotes, an index or * after '['")]
    [InlineData("$[]", 3, "empty brackets; expected a name in quotes, an index or *")]
    [InlineData("$[?@.a]", 3, "filter expressions ([?...]) are not supported")]
    [InlineData("$[:2]", 3, "array slices ([start:end]) are not supported")]
    [InlineData("$[1:2]", 4, "array slices ([start:end]) are not supported")]
    [InlineData("$[0,1]", 4, "selector lists such as [0,1] are not supported; use one selector per pair of brackets")]
    [InlineData("$['a','b']", 6, "selector lists such as [0,1] are not supported; use one selector per pair of brackets")]
    [InlineData("$[a]", 3, "expected a name in quotes, an index or * after '[', found 'a'; names go in quotes, as in ['name']")]
    [InlineData("$[😀]", 3, "expected a name in quotes, an index or * after '[', found '😀'; names go in quotes, as in ['name']")]
    [InlineData("$[\u00A0]", 3, "expected a name in quotes, an index or * after '[', found U+00A0; names go in quotes, as in ['name']")]
    [InlineData("$[0 😀]", 5, "expected ']', found '😀'")]
    [InlineData("$[0]😀", 5, "expected . or [ to start the next step, found '😀'")]
    [InlineData("$[0]\u200B", 5, "expected . or [ to start the next step, found U+200B")]
    [InlineData("$[0", 4, "expected ']' to close the '[' at column 2")]
    [InlineData("$.a[0 ", 7, "expected ']' to close the '[' at column 4")]
    [InlineData("$['a' 'b']", 7, "expected ']', found a quote (')")]
    [InlineData("$[*x]", 4, "expected ']', found 'x'")]
    [InlineData("$[-]", 4, "expected a digit after '-'")]
    [InlineData("$[-", 4, "expected a digit after '-'")]
    [InlineData("$[01]", 3, "an index has no leading zeros")]
    [InlineData("$[-01]", 3, "an index has no leading zeros")]
    [InlineData("$[-0]", 3, "-0 is not an index; use 0 for the first element or -1 for the last")]
    [InlineData("$[9007199254740992]", 3, "the index is out of range; it must be from -9007199254740991 to 9007199254740991")]
    [InlineData("$[-9007199254740992]", 3, "the index is out of range; it must be from -9007199254740991 to 9007199254740991")]
    [InlineData("$[99999999999999999999999]", 3, "the index is out of range; it must be from -9007199254740991 to 9007199254740991")]
    [InlineData("$['a", 5, "expected a closing ' for the name that starts at column 3")]
    [InlineData("$[\"a", 5, "expected a closing \" for the name that starts at column 3")]
    [InlineData("$['a\"]", 7, "expected a closing ' for the name that starts at column 3")]
    [InlineData("$['a\\", 6, "expected a closing ' for the name that starts at column 3")]
    [InlineData("$['\\x']", 4, "invalid escape \\x; use \\', \\\\, \\/, \\b, \\f, \\n, \\r, \\t or \\uXXXX")]
    [InlineData("$[\"\\x\"]", 4, "invalid escape \\x; use \\\", \\\\, \\/, \\b, \\f, \\n, \\r, \\t or \\uXXXX")]
    [InlineData("$['\\U00e9']", 4, "invalid escape \\U; use \\', \\\\, \\/, \\b, \\f, \\n, \\r, \\t or \\uXXXX")]
    [InlineData("$['say \\\"hi\\\"']", 8, "\\\" is not an escape between single quotes; write \" without the backslash")]
    [InlineData("$[\"it\\'s\"]", 6, "\\' is not an escape between double quotes; write ' without the backslash")]
    [InlineData("$['\\u12']", 4, "\\u must be followed by four hex digits")]
    [InlineData("$['\\u12G4']", 4, "\\u must be followed by four hex digits")]
    [InlineData("$['\\u+123']", 4, "\\u must be followed by four hex digits")]
    [InlineData("$['\\uDC00']", 4, "\\uDC00 is the second half of a surrogate pair, but no first half (\\uD800 to \\uDBFF) comes before it")]
    [InlineData("$['\\uD83D']", 4, "\\uD83D is the first half of a surrogate pair, so the second half (\\uDC00 to \\uDFFF) must follow it")]
    [InlineData("$['\\uD83Dx']", 4, "\\uD83D is the first half of a surrogate pair, so the second half (\\uDC00 to \\uDFFF) must follow it")]
    [InlineData("$['\\uD83D\\u0041']", 4, "\\uD83D is the first half of a surrogate pair, so the second half (\\uDC00 to \\uDFFF) must follow it")]
    [InlineData("$['a\nb']", 5, "U+000A must be escaped in a quoted name, as \\u000A")]
    [InlineData("$.😀-", 4, "expected . or [ to start the next step, found '-'; names with other characters go in brackets and quotes, as in ['content-type']")]
    [InlineData("$['😀'", 6, "expected ']' to close the '[' at column 2")]
    public void Invalid_paths_report_the_column_and_the_reason(string path, int column, string reason)
    {
        var ex = Should.Throw<JsonPathException>(() => JsonPath.Parse(path));

        ex.Column.ShouldBe(column);
        ex.Reason.ShouldBe(reason);
        ex.Path.ShouldBe(path);
        ex.Message.ShouldBe($"Invalid JSONPath at column {column}: {reason}");
        ex.ShouldBeAssignableTo<FormatException>();
    }

    [Fact]
    public void An_unpaired_surrogate_in_the_path_is_invalid()
    {
        // Built in code: attribute arguments are stored as UTF-8, which cannot hold an unpaired surrogate.
        const char High = (char)0xD800;
        const char Low = (char)0xDC00;
        string[] paths = ["$." + High, "$.a" + Low, "$['" + Low + "']", "$['" + High + "x']"];
        int[] columns = [3, 4, 4, 4];

        for (var i = 0; i < paths.Length; i++)
        {
            var ex = Should.Throw<JsonPathException>(() => JsonPath.Parse(paths[i]));
            ex.Column.ShouldBe(columns[i]);
            ex.Reason.ShouldBe("the path is not valid Unicode text: it has an unpaired surrogate");
        }
    }

    [Fact]
    public void An_unpaired_surrogate_where_no_name_can_start_is_reported_by_its_code_point()
    {
        const char High = (char)0xD800;

        var afterIndex = Should.Throw<JsonPathException>(() => JsonPath.Parse("$[0]" + High));
        var inBrackets = Should.Throw<JsonPathException>(() => JsonPath.Parse("$[" + High + "]"));

        afterIndex.Column.ShouldBe(5);
        afterIndex.Reason.ShouldBe("expected . or [ to start the next step, found U+D800");
        inBrackets.Column.ShouldBe(3);
        inBrackets.Reason.ShouldBe("expected a name in quotes, an index or * after '[', found U+D800; names go in quotes, as in ['name']");
    }

    [Fact]
    public void Exception_constructors_keep_their_message()
    {
        new JsonPathException().Column.ShouldBe(0);
        new JsonPathException("m").Message.ShouldBe("m");
        new JsonPathException("m").Reason.ShouldBeNull();
        new JsonPathException("m", new InvalidOperationException()).InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    private static string[] Select(string json, string path)
    {
        using var document = JsonDocument.Parse(json);
        return [.. JsonPath.Parse(path).Select(document.RootElement, Ct).Select(Compact)];
    }

    private static string Compact(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, JsonTools.CreateWriterOptions(indented: false)))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string[] Split(string expected) => expected.Length == 0 ? [] : expected.Split('|');
}
