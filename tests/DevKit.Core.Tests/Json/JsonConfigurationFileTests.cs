using System.Text;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsonConfigurationFileTests
{
    private const string Appsettings = """
        {
          "Logging": {
            "LogLevel": {
              "Default": "Information"
            }
          },
          // a comment
          "logging": { "loglevel": { "default": "Debug" } },
          "AllowedHosts": "*",
          "AllowedHosts": "example.com",
        }
        """;

    private static Task<JsonConfigurationResult> ReadAsync(string json) => JsonConfigurationFile.ReadAsync(FromText(json), Ct);

    private static Task<JsonConfigurationResult> ReadAsync(byte[] bytes) => JsonConfigurationFile.ReadAsync(new MemoryStream(bytes), Ct);

    [Fact]
    public async Task Every_duplicate_key_is_reported_where_it_is_with_the_line_that_set_it_first()
    {
        var result = await ReadAsync(Appsettings);

        result.IsValid.ShouldBeFalse();
        result.Problems.ShouldBe(
        [
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.DuplicateKey,
                "A duplicate key 'logging:loglevel:default' was found; it is already set at line 4 as 'Logging:LogLevel:Default' (keys ignore case).",
                8,
                30,
                "logging:loglevel:default"),
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.DuplicateKey,
                "A duplicate key 'AllowedHosts' was found; it is already set at line 9.",
                10,
                3,
                "AllowedHosts"),
        ]);
        result.Entries.ShouldBe(
        [
            new JsonConfigurationEntry("Logging:LogLevel:Default", "Information", 4, 7),
            new JsonConfigurationEntry("AllowedHosts", "*", 9, 3),
        ]);
    }

    [Fact]
    public async Task Values_follow_the_rules_of_dotnet_10()
    {
        var result = await ReadAsync("""{"a": null, "b": true, "c": false, "d": 1.50, "e": "x\ty", "f": [], "g": {}, "h": [10, {"i": "j"}]}""");

        result.IsValid.ShouldBeTrue();
        result.Entries.Select(entry => (entry.Key, entry.Value)).ShouldBe(
        [
            ("a", null),
            ("b", "True"),
            ("c", "False"),
            ("d", "1.50"),
            ("e", "x\ty"),
            ("f", string.Empty),
            ("g", null),
            ("h:0", "10"),
            ("h:1:i", "j"),
        ]);
        result.Entries.Single(entry => entry.Key == "h:0").ShouldBe(new JsonConfigurationEntry("h:0", "10", 1, 84));
    }

    [Fact]
    public async Task An_empty_object_or_array_replaces_an_earlier_value_and_the_key_keeps_its_first_spelling()
    {
        var result = await ReadAsync("{\n\"Key\": 1,\n\"KEY\": {},\n\"List\": [1],\n\"list\": []\n}");

        result.IsValid.ShouldBeTrue();
        result.Entries.ShouldBe(
        [
            new JsonConfigurationEntry("Key", null, 3, 1),
            new JsonConfigurationEntry("List:0", "1", 4, 10),
            new JsonConfigurationEntry("list", string.Empty, 5, 1),
        ]);
    }

    [Theory]
    [InlineData("""{"a": {"b": 1}, "A": {"c": 2}}""", true)]
    [InlineData("""{"a": {"b": 1}, "A": {"B": 2}}""", false)]
    [InlineData("""{"a:b": 1, "a": {"b": 2}}""", false)]
    [InlineData("""{"a": [1], "a": {"0": 2}}""", false)]
    [InlineData("""{"a": {}, "a": 1}""", false)]
    [InlineData("""{"a": 1, "a": {}}""", true)]
    [InlineData("""{"a": 1, "a": {"b": 2}}""", true)]
    public async Task Duplicates_are_values_whose_keys_match_ignoring_case(string json, bool valid)
    {
        var result = await ReadAsync(json);

        result.IsValid.ShouldBe(valid);
        result.Problems.ShouldAllBe(problem => problem.Kind == JsonConfigurationProblemKind.DuplicateKey);
    }

    [Theory]
    [InlineData("\n  [1]", "Array", 2, 3)]
    [InlineData("/* c */ \"text\"", "String", 1, 9)]
    [InlineData("42", "Number", 1, 1)]
    [InlineData("null", "Null", 1, 1)]
    public async Task The_top_level_must_be_an_object(string json, string kind, long line, long position)
    {
        var result = await ReadAsync(json);

        result.Problems.ShouldBe(
        [
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.NotAnObject,
                $"Top-level JSON element must be an object. Instead, '{kind}' was found.",
                line,
                position),
        ]);
        result.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("{\"a\": 1,,}", 1, 9, "',' is an invalid start of a property name. Expected a '\"'.")]
    [InlineData("{\n  \"a\": 1 /* open", 2, 10, "Expected end of comment, but instead reached end of data.")]
    [InlineData("", 1, 1, "The input is empty.")]
    [InlineData(" // just\n /* comments */ ", 1, 1, "The input has only comments, no JSON value.")]
    public async Task Syntax_errors_are_reported_as_the_parser_reports_them(string json, long line, long position, string message)
    {
        var result = await ReadAsync(json);

        result.Problems.ShouldBe([new JsonConfigurationProblem(JsonConfigurationProblemKind.InvalidJson, message, line, position)]);
    }

    [Fact]
    public async Task A_syntax_error_hides_duplicates_before_it_as_in_dotnet()
    {
        var result = await ReadAsync("""{"a": 1, "a": 2, "b": }""");

        result.Problems.ShouldHaveSingleItem().Kind.ShouldBe(JsonConfigurationProblemKind.InvalidJson);
    }

    [Fact]
    public async Task Unpaired_surrogate_escapes_are_reported_and_the_rest_is_still_read()
    {
        var result = await ReadAsync("""{"\ud800": {"x": 1}, "a": "\udc00", "b": 1, "b": 2}""");

        result.Problems.ShouldBe(
        [
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.InvalidString,
                "A property name has an unpaired surrogate escape such as \\uD800, which .NET cannot read.",
                1,
                2),
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.InvalidString,
                "The value of 'a' has an unpaired surrogate escape such as \\uD800, which .NET cannot read.",
                1,
                27,
                "a"),
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.DuplicateKey,
                "A duplicate key 'b' was found; it is already set at line 1.",
                1,
                45,
                "b"),
        ]);
        result.Entries.Select(entry => entry.Key).ShouldBe(["a", "b"]);
    }

    [Fact]
    public async Task Text_that_is_not_utf8_is_reported_although_dotnet_would_read_it()
    {
        byte[] latin1 = [.. "{\n  \"city\": \"M"u8.ToArray(), 0xFC, .. "nchen\"\n}"u8.ToArray()];

        var result = await ReadAsync(latin1);

        result.Problems.ShouldBe(
        [
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.InvalidEncoding,
                "The input is not UTF-8 (byte 0xFC); JSONC text must be UTF-8, or UTF-16 or UTF-32 with a byte-order mark.",
                2,
                13),
        ]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UTF16_with_a_byte_order_mark_is_read(bool bigEndian)
    {
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes("{\n  // café\n  \"a\": \"😀\",\n}")];

        var result = await ReadAsync(bytes);

        result.IsValid.ShouldBeTrue();
        result.Entries.ShouldBe([new JsonConfigurationEntry("a", "😀", 3, 3)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UTF32_with_a_byte_order_mark_is_read(bool bigEndian)
    {
        var encoding = new UTF32Encoding(bigEndian, byteOrderMark: true);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes("""{"a": "é"}""")];

        var result = await ReadAsync(bytes);

        result.Entries.ShouldBe([new JsonConfigurationEntry("a", "é", 1, 2)]);
    }

    [Fact]
    public async Task Invalid_UTF16_is_reported_where_the_bad_code_unit_is()
    {
        byte[] bytes = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("{\n  \"é\": \""), 0x00, 0xD8, .. Encoding.Unicode.GetBytes("\"}")];

        var result = await ReadAsync(bytes);

        result.Problems.ShouldBe(
        [
            new JsonConfigurationProblem(
                JsonConfigurationProblemKind.InvalidEncoding,
                "The input is not valid UTF-16, which its byte-order mark announces; JSONC text must be valid Unicode.",
                2,
                10),
        ]);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'{', 0x00, (byte)'}' }, "UTF-16", 1, 2)] // an odd byte at the end
    [InlineData(new byte[] { 0xFE, 0xFF, 0xDC, 0x00 }, "UTF-16", 1, 1)] // a low surrogate first
    [InlineData(new byte[] { 0xFE, 0xFF, 0xD8, 0x00, 0x00, 0x41 }, "UTF-16", 1, 1)] // a high surrogate, then no low one
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, (byte)'{', 0, 0, 0, 0x00, 0xD8, 0, 0 }, "UTF-32", 1, 2)] // a surrogate code point
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0, 0, 0, (byte)'{', 0, 0 }, "UTF-32", 1, 2)] // two bytes too few
    public async Task Invalid_UTF16_and_UTF32_are_reported(byte[] bytes, string encoding, long line, long position)
    {
        var result = await ReadAsync(bytes);

        var problem = result.Problems.ShouldHaveSingleItem();
        problem.Kind.ShouldBe(JsonConfigurationProblemKind.InvalidEncoding);
        problem.Message.ShouldStartWith($"The input is not valid {encoding}");
        (problem.Line, problem.Position).ShouldBe((line, position));
    }

    [Fact]
    public async Task A_slow_stream_is_read_to_the_end()
    {
        var bytes = Encoding.UTF8.GetBytes(Appsettings);

        var result = await JsonConfigurationFile.ReadAsync(new TrickleStream(bytes, 3), Ct);

        result.Problems.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Null_input_is_rejected()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => JsonConfigurationFile.ReadAsync(null!, Ct));
    }

    [Fact]
    public void Describe_names_the_position_when_there_is_one()
    {
        new JsonConfigurationProblem(JsonConfigurationProblemKind.InvalidJson, "Broken.", 3, 7).Describe()
            .ShouldBe("invalid JSONC at line 3, position 7: Broken.");
        new JsonConfigurationProblem(JsonConfigurationProblemKind.InvalidEncoding, "Broken.", null, null).Describe()
            .ShouldBe("invalid JSONC: Broken.");
    }

    [Theory]
    [InlineData(JsonConfigurationProblemKind.NotAnObject)]
    [InlineData(JsonConfigurationProblemKind.DuplicateKey)]
    [InlineData(JsonConfigurationProblemKind.InvalidString)]
    public void Describe_calls_valid_jsonc_that_dotnet_would_not_load_invalid_configuration(JsonConfigurationProblemKind kind)
    {
        new JsonConfigurationProblem(kind, "Wrong.", 2, 3).Describe().ShouldBe("invalid configuration at line 2, position 3: Wrong.");
    }
}
