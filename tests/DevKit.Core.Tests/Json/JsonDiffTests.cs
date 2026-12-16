using System.Buffers;
using System.Text;
using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsonDiffTests
{
    /// <summary>Reads both documents as the CLI does and returns the text output, one string per line.</summary>
    private static async Task<string[]> DiffAsync(string left, string right)
    {
        using var leftDocument = await JsonDiff.ReadDocumentAsync(FromText(left), Ct);
        using var rightDocument = await JsonDiff.ReadDocumentAsync(FromText(right), Ct);
        var output = new MemoryStream();

        var count = await JsonDiff.WriteTextAsync(JsonDiff.Compare(leftDocument.RootElement, rightDocument.RootElement, Ct), output, Ct);

        var lines = ToText(output).Split('\n')[..^1];
        lines.Length.ShouldBe(count);
        return lines;
    }

    private static async Task<string> DiffJsonAsync(string left, string right)
    {
        using var leftDocument = await JsonDiff.ReadDocumentAsync(FromText(left), Ct);
        using var rightDocument = await JsonDiff.ReadDocumentAsync(FromText(right), Ct);
        var output = new MemoryStream();

        await JsonDiff.WriteJsonAsync(JsonDiff.Compare(leftDocument.RootElement, rightDocument.RootElement, Ct), output, Ct);

        return ToText(output);
    }

    /// <summary>Reads JSON that is valid (json validate accepts it) but cannot be compared, and returns the error.</summary>
    private static async Task<string> ReadErrorAsync(string json)
    {
        (await JsonTools.ValidateAsync(FromText(json), Ct)).IsValid.ShouldBeTrue();

        var exception = await Should.ThrowAsync<InvalidDataException>(() => JsonDiff.ReadDocumentAsync(FromText(json), Ct));
        return exception.Message;
    }

    [Theory]
    [InlineData("""{"a":1,"b":{"c":[1,2],"d":"x"}}""", "{ \"b\" : { \"d\" : \"x\", \"c\" : [ 1 , 2 ] },\r\n  \"a\" : 1 }\n")]
    [InlineData("[]", " [ ] ")]
    [InlineData("{}", "{ }")]
    [InlineData("null", "null")]
    [InlineData("true", "true")]
    [InlineData("\"text\"", "\"text\"")]
    [InlineData("""[{"b":2,"a":1},{"d":[{"f":6,"e":5}]}]""", """[{"a":1,"b":2},{"d":[{"e":5,"f":6}]}]""")]
    public async Task Equal_documents_have_no_differences_whatever_the_key_order_and_whitespace(string left, string right)
    {
        (await DiffAsync(left, right)).ShouldBeEmpty();
        (await DiffAsync(right, left)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Nested_objects_report_each_added_removed_and_changed_member_in_name_order()
    {
        var lines = await DiffAsync(
            """{"user":{"name":"Ada","address":{"city":"London","zip":"N1"},"old":true}}""",
            """{"user":{"new":[1],"address":{"zip":"N1","country":"FR","city":"Paris"},"name":"Ada"}}""");

        lines.ShouldBe([
            "~ $.user.address.city \"London\" -> \"Paris\"",
            "+ $.user.address.country \"FR\"",
            "+ $.user.new [1]",
            "- $.user.old true",
        ]);
    }

    [Fact]
    public async Task Added_and_removed_containers_are_printed_whole_on_one_line()
    {
        var lines = await DiffAsync(
            "{\n  \"gone\": {\n    \"a\": [1, 2],\n    \"b\": { }\n  }\n}",
            """{"added":[{"x":null},[]]}""");

        lines.ShouldBe([
            """+ $.added [{"x":null},[]]""",
            """- $.gone {"a":[1,2],"b":{}}""",
        ]);
    }

    [Fact]
    public async Task Names_are_sorted_ordinally_and_indexes_numerically()
    {
        var lines = await DiffAsync(
            """{"b":1,"B":1,"a":1,"_":1,"10":1,"9":1,"items":[0,1,2,3,4,5,6,7,8,9,10,11]}""",
            """{"b":2,"B":2,"a":2,"_":2,"10":2,"9":2,"items":[0,1,-2,3,4,5,6,7,8,9,-10,11]}""");

        lines.ShouldBe([
            "~ $['10'] 1 -> 2",
            "~ $['9'] 1 -> 2",
            "~ $.B 1 -> 2",
            "~ $._ 1 -> 2",
            "~ $.a 1 -> 2",
            "~ $.b 1 -> 2",
            "~ $.items[2] 2 -> -2",
            "~ $.items[10] 10 -> -10",
        ]);
    }

    [Fact]
    public async Task A_longer_right_array_adds_items()
    {
        (await DiffAsync("[1,2,3]", "[1,2,3,4,{\"five\":5}]")).ShouldBe([
            "+ $[3] 4",
            """+ $[4] {"five":5}""",
        ]);
    }

    [Fact]
    public async Task A_shorter_right_array_removes_items()
    {
        (await DiffAsync("""{"a":[1,{"b":2},[3]]}""", """{"a":[1]}""")).ShouldBe([
            """- $.a[1] {"b":2}""",
            "- $.a[2] [3]",
        ]);
    }

    [Fact]
    public async Task Arrays_are_compared_by_index_so_an_insertion_shifts_the_items_after_it()
    {
        (await DiffAsync("[1,2,3]", "[0,1,2,3]")).ShouldBe([
            "~ $[0] 1 -> 0",
            "~ $[1] 2 -> 1",
            "~ $[2] 3 -> 2",
            "+ $[3] 3",
        ]);
    }

    [Fact]
    public async Task Arrays_of_objects_are_compared_item_by_item()
    {
        var lines = await DiffAsync(
            """{"users":[{"id":1,"name":"Ada"},{"id":2,"name":"Linus"}]}""",
            """{"users":[{"name":"Ada","id":1},{"name":"Grace","id":2,"admin":true}]}""");

        lines.ShouldBe([
            "+ $.users[1].admin true",
            "~ $.users[1].name \"Linus\" -> \"Grace\"",
        ]);
    }

    [Theory]
    [InlineData("""{"a":1}""", """{"a":"1"}""", "~ $.a 1 -> \"1\"")]
    [InlineData("""{"a":null}""", """{"a":false}""", "~ $.a null -> false")]
    [InlineData("""{"a":true}""", """{"a":false}""", "~ $.a true -> false")]
    [InlineData("""{"a":0}""", """{"a":false}""", "~ $.a 0 -> false")]
    [InlineData("""{"a":""}""", """{"a":null}""", """~ $.a "" -> null""")]
    [InlineData("""{"a":{"b":1}}""", """{"a":[1]}""", """~ $.a {"b":1} -> [1]""")]
    [InlineData("""{"a":[]}""", """{"a":{}}""", "~ $.a [] -> {}")]
    [InlineData("""{"a":{"x":1,"y":[2]}}""", """{"a":"x"}""", "~ $.a {\"x\":1,\"y\":[2]} -> \"x\"")]
    [InlineData("[1]", """{"0":1}""", """~ $ [1] -> {"0":1}""")]
    [InlineData("1", "2", "~ $ 1 -> 2")]
    [InlineData("\"a\"", "null", "~ $ \"a\" -> null")]
    public async Task A_change_of_type_replaces_the_whole_value_without_descending(string left, string right, string expected)
    {
        (await DiffAsync(left, right)).ShouldBe([expected]);
    }

    [Theory]
    [InlineData("{}", """{"a":1}""", "+ $.a 1")]
    [InlineData("""{"a":1}""", "{}", "- $.a 1")]
    [InlineData("[]", "[null]", "+ $[0] null")]
    [InlineData("[{}]", "[]", "- $[0] {}")]
    [InlineData("""{"a":[]}""", """{"a":[[]]}""", "+ $.a[0] []")]
    [InlineData("""{"a":{}}""", """{"a":{"b":{}}}""", "+ $.a.b {}")]
    public async Task Empty_containers_gain_or_lose_members_and_items(string left, string right, string expected)
    {
        (await DiffAsync(left, right)).ShouldBe([expected]);
    }

    [Fact]
    public async Task Nested_arrays_of_different_lengths_are_compared_at_every_level()
    {
        var lines = await DiffAsync(
            """{"m":[[1,2,3],[4],[],[[5]]]}""",
            """{"m":[[1],[4,5,6],[7],[[5,8]],[9]]}""");

        lines.ShouldBe([
            "- $.m[0][1] 2",
            "- $.m[0][2] 3",
            "+ $.m[1][1] 5",
            "+ $.m[1][2] 6",
            "+ $.m[2][0] 7",
            "+ $.m[3][0][1] 8",
            "+ $.m[4] [9]",
        ]);
    }

    [Fact]
    public async Task A_difference_at_the_deepest_level_the_reader_allows_gets_its_full_path()
    {
        // JsonDocument reads at most 64 levels; the comparison walks them without recursion.
        const int Depth = 64;
        var left = new string('[', Depth) + "1" + new string(']', Depth);
        var right = new string('[', Depth) + "2" + new string(']', Depth);

        var lines = await DiffAsync(left, right);

        lines.ShouldBe([$"~ ${string.Concat(Enumerable.Repeat("[0]", Depth))} 1 -> 2"]);
    }

    [Fact]
    public async Task Unicode_and_other_non_identifier_names_use_bracket_notation()
    {
        var lines = await DiffAsync(
            """{"café":{"名前":"A"},"a b":[{"x-y":1}],"emoji 😀":1,"":1,"it's":1}""",
            """{"café":{"名前":"B"},"a b":[{"x-y":2}],"emoji 😀":2,"":2,"it's":2}""");

        lines.ShouldBe([
            "~ $[''] 1 -> 2",
            "~ $['a b'][0]['x-y'] 1 -> 2",
            "~ $['café']['名前'] \"A\" -> \"B\"",
            "~ $['emoji 😀'] 1 -> 2",
            "~ $['it\\'s'] 1 -> 2",
        ]);
    }

    [Theory]
    [InlineData("name", "$.name")]
    [InlineData("_id", "$._id")]
    [InlineData("a1_B2", "$.a1_B2")]
    [InlineData("1a", "$['1a']")]
    [InlineData("0", "$['0']")]
    [InlineData("café", "$['café']")]
    [InlineData("名前", "$['名前']")]
    [InlineData("😀", "$['😀']")]
    [InlineData("first name", "$['first name']")]
    [InlineData("a.b", "$['a.b']")]
    [InlineData("a-b", "$['a-b']")]
    [InlineData("$", "$['$']")]
    [InlineData("", "$['']")]
    [InlineData("it's", "$['it\\'s']")]
    [InlineData("back\\slash", "$['back\\\\slash']")]
    [InlineData("\"quoted\"", "$['\"quoted\"']")]
    [InlineData("\b\f\n\r\t", "$['\\b\\f\\n\\r\\t']")]
    [InlineData("\u0000\u0001\u001f", "$['\\u0000\\u0001\\u001f']")]
    [InlineData("\u007f", "$['\u007f']")]
    public void Member_paths_use_dots_for_ascii_identifiers_and_escaped_brackets_otherwise(string name, string expected)
    {
        JsonDiff.MemberPath(JsonDiff.RootPath, name).ShouldBe(expected);
    }

    [Fact]
    public void Paths_compose()
    {
        var path = JsonDiff.IndexPath(JsonDiff.MemberPath(JsonDiff.MemberPath("$", "a b"), "items"), 12);

        path.ShouldBe("$['a b'].items[12]");
    }

    [Theory]
    [InlineData("name")]
    [InlineData("_id")]
    [InlineData("1a")]
    [InlineData("café")]
    [InlineData("名前")]
    [InlineData("😀")]
    [InlineData("first name")]
    [InlineData("a.b")]
    [InlineData("$")]
    [InlineData("")]
    [InlineData("it's")]
    [InlineData("back\\slash")]
    [InlineData("\"quoted\"")]
    [InlineData("['x']")]
    [InlineData("\b\f\n\r\t")]
    [InlineData("\u0000\u0001\u001f")]
    [InlineData("\u007f")]
    [InlineData("\u2028\u200b")]
    public void Member_paths_are_json_query_paths_that_select_that_member(string name)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("decoy", 0);
            writer.WriteNumber(name, 1);
            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        var query = JsonPath.Parse(JsonDiff.MemberPath(JsonDiff.RootPath, name));

        query.Select(document.RootElement, Ct).Select(value => value.GetInt32()).ShouldBe([1]);
    }

    [Fact]
    public async Task Every_difference_path_is_a_json_query_path_that_selects_the_values_that_differ()
    {
        using var left = await JsonDiff.ReadDocumentAsync(
            FromText("""{"café":{"名前":"A","tags":[1,2,3]},"a b":[{"x-y":1}],"it's":{"\n":true},"gone":null}"""), Ct);
        using var right = await JsonDiff.ReadDocumentAsync(
            FromText("""{"café":{"名前":"B","tags":[1,2]},"a b":[{"x-y":2},{}],"it's":{"\n":false},"new":[]}"""), Ct);

        var differences = JsonDiff.Compare(left.RootElement, right.RootElement, Ct).ToList();

        differences.Select(difference => difference.Path).ShouldBe([
            "$['a b'][0]['x-y']",
            "$['a b'][1]",
            "$['café'].tags[2]",
            "$['café']['名前']",
            "$.gone",
            "$['it\\'s']['\\n']",
            "$.new",
        ]);
        foreach (var difference in differences)
        {
            var query = JsonPath.Parse(difference.Path);
            Select(query, left.RootElement).ShouldBe(RawText(difference.Left));
            Select(query, right.RootElement).ShouldBe(RawText(difference.Right));
        }

        static string[] Select(JsonPath query, JsonElement root) => [.. query.Select(root, Ct).Select(value => value.GetRawText())];

        static string[] RawText(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? [] : [value.GetRawText()];
    }

    [Theory]
    [InlineData("1", "1.0")]
    [InlineData("1", "1e0")]
    [InlineData("1", "10E-1")]
    [InlineData("1", "0.1e1")]
    [InlineData("100", "1E+2")]
    [InlineData("0.001", "1e-3")]
    [InlineData("1.50", "1.5")]
    [InlineData("12.3400e2", "1234")]
    [InlineData("-2.5", "-25e-1")]
    [InlineData("0", "-0")]
    [InlineData("0", "0.000e-5")]
    [InlineData("-0.0", "0e10")]
    [InlineData("123456789012345678901234567890", "1.2345678901234567890123456789e29")]
    [InlineData("1e99999999999999999999", "10e99999999999999999998")]
    public void Numbers_with_the_same_decimal_value_are_equal(string left, string right)
    {
        JsonDiff.NumbersEqual(Encoding.ASCII.GetBytes(left), Encoding.ASCII.GetBytes(right)).ShouldBeTrue();
        JsonDiff.NumbersEqual(Encoding.ASCII.GetBytes(right), Encoding.ASCII.GetBytes(left)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("9007199254740993", "9007199254740992")]
    [InlineData("0.1", "0.10000000000000001")]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567891")]
    [InlineData("1e400", "1e401")]
    [InlineData("1e-400", "0")]
    [InlineData("1", "-1")]
    [InlineData("-0.5", "0.5")]
    [InlineData("10", "1")]
    [InlineData("1e2", "1e3")]
    [InlineData("1", "2")]
    public void Numbers_with_different_decimal_values_differ_even_when_doubles_would_not(string left, string right)
    {
        JsonDiff.NumbersEqual(Encoding.ASCII.GetBytes(left), Encoding.ASCII.GetBytes(right)).ShouldBeFalse();
        JsonDiff.NumbersEqual(Encoding.ASCII.GetBytes(right), Encoding.ASCII.GetBytes(left)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("abc")]
    [InlineData(".5")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("1.5x")]
    public void A_value_that_is_not_a_number_cannot_be_compared_as_one(string text)
    {
        Should.Throw<FormatException>(() => JsonDiff.NumbersEqual("2"u8, Encoding.ASCII.GetBytes(text)));
    }

    [Fact]
    public async Task Large_numbers_are_compared_exactly_and_printed_as_written()
    {
        var lines = await DiffAsync(
            """{"id":9007199254740993,"price":12345678901234567890.123456789012345,"same":1.0,"tiny":1e-400}""",
            """{"id":9007199254740992,"price":12345678901234567890.123456789012346,"same":1,"tiny":0}""");

        lines.ShouldBe([
            "~ $.id 9007199254740993 -> 9007199254740992",
            "~ $.price 12345678901234567890.123456789012345 -> 12345678901234567890.123456789012346",
            "~ $.tiny 1e-400 -> 0",
        ]);
    }

    [Theory]
    [InlineData("\"caf\\u00e9\"", "\"café\"")]
    [InlineData("\"a\\/b\"", "\"a/b\"")]
    [InlineData("\"a\\nb\"", "\"a\\u000ab\"")]
    [InlineData("\"\\ud83d\\ude00\"", "\"😀\"")]
    public async Task Strings_are_compared_after_unescaping(string left, string right)
    {
        (await DiffAsync(left, right)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"a\"", "\"A\"", "~ $ \"a\" -> \"A\"")]
    [InlineData("\"\u00e9\"", "\"e\u0301\"", "~ $ \"\u00e9\" -> \"e\u0301\"")]
    [InlineData("\"a \"", "\"a\"", "~ $ \"a \" -> \"a\"")]
    [InlineData("\"x\\\\y\"", "\"x\\\\z\"", "~ $ \"x\\\\y\" -> \"x\\\\z\"")]
    public async Task Strings_are_compared_ordinally_without_case_folding_or_normalization(string left, string right, string expected)
    {
        (await DiffAsync(left, right)).ShouldBe([expected]);
    }

    [Fact]
    public async Task Escaped_names_match_unescaped_ones()
    {
        (await DiffAsync("""{"café":1}""", """{"café":1}""")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_difference_stays_on_one_line_and_non_ascii_text_stays_readable()
    {
        var lines = await DiffAsync(
            """{"note":"line 1\nline 2\ttab","name":"café"}""",
            """{"note":"line 1","name":"Zoë <b>"}""");

        lines.ShouldBe([
            "~ $.name \"café\" -> \"Zoë <b>\"",
            "~ $.note \"line 1\\nline 2\\ttab\" -> \"line 1\"",
        ]);
    }

    [Fact]
    public async Task Json_output_is_an_indented_array_without_the_missing_side()
    {
        var json = await DiffJsonAsync(
            """{"a":1,"c":{"d":"é"}}""",
            """{"a":2,"b":null}""");

        json.ShouldBe("""
            [
              {
                "op": "changed",
                "path": "$.a",
                "left": 1,
                "right": 2
              },
              {
                "op": "added",
                "path": "$.b",
                "right": null
              },
              {
                "op": "removed",
                "path": "$.c",
                "left": {
                  "d": "é"
                }
              }
            ]

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Json_output_escapes_paths_as_json_strings()
    {
        var json = await DiffJsonAsync("""{"it's":1}""", """{"it's":2}""");

        using var document = JsonDocument.Parse(json);
        document.RootElement[0].GetProperty("path").GetString().ShouldBe("$['it\\'s']");
    }

    [Fact]
    public async Task Json_output_for_equal_documents_is_an_empty_array()
    {
        (await DiffJsonAsync("""{"a":[1]}""", """{ "a": [ 1.0 ] }""")).ShouldBe("[]\n");
    }

    [Fact]
    public async Task Equal_documents_write_no_text()
    {
        var output = new MemoryStream();
        using var document = JsonDocument.Parse("""{"a":1}""");

        var count = await JsonDiff.WriteTextAsync(JsonDiff.Compare(document.RootElement, document.RootElement, Ct), output, Ct);

        count.ShouldBe(0);
        output.Length.ShouldBe(0);
    }

    [Fact]
    public async Task Many_differences_are_written_in_full_across_buffer_flushes()
    {
        const int Count = 20_000;
        var left = "[" + string.Join(',', Enumerable.Range(0, Count)) + "]";
        var right = "[" + string.Join(',', Enumerable.Range(1, Count)) + "]";

        var lines = await DiffAsync(left, right);
        var json = await DiffJsonAsync(left, right);

        lines.Length.ShouldBe(Count);
        lines[0].ShouldBe("~ $[0] 0 -> 1");
        lines[^1].ShouldBe($"~ $[{Count - 1}] {Count - 1} -> {Count}");
        using var document = JsonDocument.Parse(json);
        document.RootElement.GetArrayLength().ShouldBe(Count);
        document.RootElement[Count - 1].GetProperty("path").GetString().ShouldBe($"$[{Count - 1}]");
    }

    [Fact]
    public void Compare_returns_the_values_of_both_sides()
    {
        using var left = JsonDocument.Parse("""{"a":1,"b":2}""");
        using var right = JsonDocument.Parse("""{"b":3,"c":4}""");

        var differences = JsonDiff.Compare(left.RootElement, right.RootElement, Ct).ToList();

        differences.Select(d => (d.Kind, d.Path)).ShouldBe([
            (JsonDiffKind.Removed, "$.a"),
            (JsonDiffKind.Changed, "$.b"),
            (JsonDiffKind.Added, "$.c"),
        ]);
        differences[0].Left.GetInt32().ShouldBe(1);
        differences[0].Right.ValueKind.ShouldBe(JsonValueKind.Undefined);
        differences[1].Left.GetInt32().ShouldBe(2);
        differences[1].Right.GetInt32().ShouldBe(3);
        differences[2].Left.ValueKind.ShouldBe(JsonValueKind.Undefined);
        differences[2].Right.GetInt32().ShouldBe(4);
    }

    [Fact]
    public void Compare_needs_two_values()
    {
        using var document = JsonDocument.Parse("1");

        Should.Throw<ArgumentException>(() => JsonDiff.Compare(default, document.RootElement)).ParamName.ShouldBe("left");
        Should.Throw<ArgumentException>(() => JsonDiff.Compare(document.RootElement, default)).ParamName.ShouldBe("right");
    }

    [Fact]
    public void Compare_rejects_repeated_names_that_were_not_checked_on_reading()
    {
        using var left = JsonDocument.Parse("""{"a":1,"a":2}""");
        using var right = JsonDocument.Parse("""{"a":1}""");

        var exception = Should.Throw<ArgumentException>(() => JsonDiff.Compare(left.RootElement, right.RootElement).ToList());

        exception.Message.ShouldBe("""The object at $ has the property name "a" more than once, so it cannot be compared.""");
    }

    [Fact]
    public async Task Compare_stops_when_cancelled()
    {
        using var left = JsonDocument.Parse("""{"a":1}""");
        using var right = JsonDocument.Parse("""{"a":2}""");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Should.Throw<OperationCanceledException>(() => JsonDiff.Compare(left.RootElement, right.RootElement, cancelled.Token).ToList());
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""", """The object at $ has the property name "a" more than once, so it cannot be compared.""")]
    [InlineData("""{"x":[{"id":1},{"id":1,"id":2}]}""", """The object at $.x[1] has the property name "id" more than once, so it cannot be compared.""")]
    [InlineData("""{"a":1,"\u0061":2}""", """The object at $ has the property name "a" more than once, so it cannot be compared.""")]
    [InlineData("""{"o k":{"\n":1,"\n":2}}""", """The object at $['o k'] has the property name "\n" more than once, so it cannot be compared.""")]
    public async Task Reading_rejects_repeated_property_names_and_says_where(string json, string expected)
    {
        (await ReadErrorAsync(json)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("""{"s":"\ud800"}""", """The string at $.s has an unpaired surrogate escape such as \ud800; it is not valid Unicode text.""")]
    [InlineData("""["ok","x\udc00y"]""", """The string at $[1] has an unpaired surrogate escape such as \ud800; it is not valid Unicode text.""")]
    [InlineData("""{"o":{"\ud800":1}}""", """A property name in the object at $.o has an unpaired surrogate escape such as \ud800; it is not valid Unicode text.""")]
    public async Task Reading_rejects_unpaired_surrogate_escapes_and_says_where(string json, string expected)
    {
        (await ReadErrorAsync(json)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("""{"a":{"a":1},"b":[{"a":1},{"a":2}]}""")]
    [InlineData("""["😀","\\ud800 is only text here"]""")]
    public async Task Reading_accepts_names_repeated_in_different_objects_and_valid_escapes(string json)
    {
        using var document = await JsonDiff.ReadDocumentAsync(FromText(json), Ct);

        JsonDiff.Compare(document.RootElement, document.RootElement, Ct).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[1,")]
    [InlineData("")]
    [InlineData("{} {}")]
    [InlineData("// comment\n{}")]
    public async Task Reading_rejects_invalid_json(string json)
    {
        await Should.ThrowAsync<JsonException>(() => JsonDiff.ReadDocumentAsync(FromText(json), Ct));
    }

    [Fact]
    public async Task Reading_rejects_input_that_is_not_utf8()
    {
        var input = new MemoryStream([.. "\"Jos"u8.ToArray(), 0xE9, (byte)'"']);

        var exception = await Should.ThrowAsync<JsonException>(() => JsonDiff.ReadDocumentAsync(input, Ct));

        exception.Message.ShouldStartWith("The input is not UTF-8 (byte 0xE9)");
    }

    [Theory]
    [InlineData(JsonDiffKind.Added, "added")]
    [InlineData(JsonDiffKind.Removed, "removed")]
    [InlineData(JsonDiffKind.Changed, "changed")]
    public void Operation_names_match_the_json_output(JsonDiffKind kind, string expected)
    {
        JsonDiff.OperationName(kind).ShouldBe(expected);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => JsonDiff.OperationName((JsonDiffKind)42));
        Should.Throw<ArgumentOutOfRangeException>(() => JsonDiff.IndexPath("$", -1));
        Should.Throw<ArgumentNullException>(() => JsonDiff.IndexPath(null!, 0));
        Should.Throw<ArgumentNullException>(() => JsonDiff.MemberPath("$", null!));
        Should.Throw<ArgumentNullException>(() => JsonDiff.MemberPath(null!, "a"));
    }

    [Fact]
    public async Task Async_arguments_are_checked()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => JsonDiff.ReadDocumentAsync(null!, Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonDiff.WriteTextAsync(null!, new MemoryStream(), Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonDiff.WriteTextAsync([], null!, Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonDiff.WriteJsonAsync(null!, new MemoryStream(), Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonDiff.WriteJsonAsync([], null!, Ct));
    }
}
