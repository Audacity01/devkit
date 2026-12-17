using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsonToolsTests
{
    [Theory]
    [InlineData("""{"a":1,"b":[true,null]}""", "{\n  \"a\": 1,\n  \"b\": [\n    true,\n    null\n  ]\n}\n")]
    [InlineData("[]", "[]\n")]
    [InlineData("  42  ", "42\n")]
    [InlineData("\"text\"", "\"text\"\n")]
    public async Task Format_pretty_prints_with_two_spaces_and_lf(string input, string expected)
    {
        var output = new MemoryStream();

        await JsonTools.FormatAsync(FromText(input), output, JsonFormatOptions.Pretty, Ct);

        ToText(output).ShouldBe(expected);
    }

    [Theory]
    [InlineData(0, "{\n\"a\": [\n1\n]\n}\n")]
    [InlineData(4, "{\n    \"a\": [\n        1\n    ]\n}\n")]
    public async Task Format_honours_indent_size(int indent, string expected)
    {
        var output = new MemoryStream();

        await JsonTools.FormatAsync(FromText("""{"a":[1]}"""), output, new JsonFormatOptions { IndentSize = indent }, Ct);

        ToText(output).ShouldBe(expected);
    }

    [Fact]
    public async Task Minify_removes_all_insignificant_whitespace()
    {
        var output = new MemoryStream();

        await JsonTools.FormatAsync(FromText("{\n  \"a\" : [ 1, 2 ],\r\n  \"b\": { }\n}"), output, JsonFormatOptions.Minified, Ct);

        ToText(output).ShouldBe("{\"a\":[1,2],\"b\":{}}\n");
    }

    [Theory]
    [InlineData("""{"name":"café ☕ 日本"}""", """{"name":"café ☕ 日本"}""")]
    [InlineData("""{"html":"<b>&amp;</b> + 'q'"}""", """{"html":"<b>&amp;</b> + 'q'"}""")]
    [InlineData("""{"escaped":"\u00e9 \u2615"}""", """{"escaped":"é ☕"}""")]
    [InlineData("""{"quote":"a\"b\\c\nd"}""", """{"quote":"a\"b\\c\nd"}""")]
    public async Task Format_does_not_re_escape_readable_characters(string input, string expected)
    {
        var output = new MemoryStream();

        await JsonTools.FormatAsync(FromText(input), output, JsonFormatOptions.Minified, Ct);

        ToText(output).ShouldBe(expected + "\n");
    }

    [Fact]
    public async Task Format_accepts_a_utf8_byte_order_mark()
    {
        var input = new MemoryStream([0xEF, 0xBB, 0xBF, .. "[1]"u8.ToArray()]);
        var output = new MemoryStream();

        await JsonTools.FormatAsync(input, output, JsonFormatOptions.Minified, Ct);

        ToText(output).ShouldBe("[1]\n");
    }

    [Fact]
    public async Task Format_throws_on_invalid_json()
    {
        await Should.ThrowAsync<JsonException>(
            () => JsonTools.FormatAsync(FromText("{\"a\":}"), new MemoryStream(), JsonFormatOptions.Pretty, Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Format_reports_an_unpaired_surrogate_escape_and_writes_nothing(bool indented)
    {
        var output = new MemoryStream();

        var ex = await Should.ThrowAsync<FormatException>(() => JsonTools.FormatAsync(
            FromText("""{"ok": [1, 2], "\udc00": "x"}"""), output, new JsonFormatOptions { Indented = indented }, Ct));

        ex.Message.ShouldBe("A string has an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.");
        output.Length.ShouldBe(0);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(17)]
    public async Task Format_rejects_out_of_range_indent(int indent)
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => JsonTools.FormatAsync(FromText("{}"), new MemoryStream(), new JsonFormatOptions { IndentSize = indent }, Ct));
    }

    [Theory]
    [InlineData("{}", JsonValueKind.Object)]
    [InlineData("[1,2]", JsonValueKind.Array)]
    [InlineData("\"s\"", JsonValueKind.String)]
    [InlineData("null", JsonValueKind.Null)]
    public async Task Validate_accepts_any_single_value(string input, JsonValueKind kind)
    {
        var result = await JsonTools.ValidateAsync(FromText(input), Ct);

        result.IsValid.ShouldBeTrue();
        result.RootKind.ShouldBe(kind);
        result.Describe().ShouldBe($"valid JSON ({kind.ToString().ToLowerInvariant()})");
    }

    [Theory]
    [InlineData("{\"a\": 1,}", 1, 9)]
    [InlineData("{\n  \"a\": tru\n}", 2, 11)]
    [InlineData("", 1, 1)]
    [InlineData("// comment\n{}", 1, 1)]
    [InlineData("{} {}", 1, 4)]
    public async Task Validate_reports_one_based_line_and_position(string input, long line, long position)
    {
        var result = await JsonTools.ValidateAsync(FromText(input), Ct);

        result.IsValid.ShouldBeFalse();
        result.Line.ShouldBe(line);
        result.Position.ShouldBe(position);
        result.Error.ShouldNotBeNullOrWhiteSpace();
        result.Error.ShouldNotContain("LineNumber");
        result.Describe().ShouldStartWith($"invalid JSON at line {line}, position {position}: ");
    }

    [Theory]
    [InlineData("", "The input is empty.")]
    [InlineData(" \r\n\t", "The input is empty.")]
    [InlineData("[1,]", "The JSON array contains a trailing comma at the end.")]
    public async Task Validate_errors_speak_to_the_user_not_to_the_calling_code(string input, string error)
    {
        var result = await JsonTools.ValidateAsync(FromText(input), Ct);

        result.Error.ShouldBe(error);
    }

    [Theory]
    [InlineData("{\"Debug\": tru, \"Password\": \"hunter2\"}", "'tru,' is an invalid JSON literal. Expected the literal 'true'.")]
    [InlineData("{\"Debug\": fals\n, \"Password\": \"hunter2\"}", "'fals' is an invalid JSON literal. Expected the literal 'false'.")]
    [InlineData("{\"Debug\": nulx \"hunter2\"}", "'nulx' is an invalid JSON literal. Expected the literal 'null'.")]
    [InlineData("[tRue, \"hunter2\"]", "'tR' is an invalid JSON literal. Expected the literal 'true'.")]
    [InlineData("[né, \"hunter2\"]", "'né' is an invalid JSON literal. Expected the literal 'null'.")]
    [InlineData("[nu", "'nu' is an invalid JSON literal. Expected the literal 'null'.")]
    [InlineData("{\"a\": tru}", "'tru}' is an invalid JSON literal. Expected the literal 'true'.")]
    [InlineData("{\"a\": tru, \"b\": \" LineNumber: 0 | x\"}", "'tru,' is an invalid JSON literal. Expected the literal 'true'.")]
    public async Task A_misspelt_literal_is_quoted_without_the_rest_of_the_input(string input, string error)
    {
        // The parser's own message quotes everything from the literal to the end of the input, values included.
        var result = await JsonTools.ValidateAsync(FromText(input), Ct);

        result.Error.ShouldBe(error);
        result.Error!.ShouldNotContain("hunter2");
    }

    [Fact]
    public async Task Format_rejects_input_that_is_not_utf8_and_reports_where()
    {
        byte[] latin1 = [.. "{\n  \"city\": \"M"u8.ToArray(), 0xFC, .. "nchen\"\n}"u8.ToArray()];

        var ex = await Should.ThrowAsync<JsonException>(
            () => JsonTools.FormatAsync(new MemoryStream(latin1), new MemoryStream(), JsonFormatOptions.Pretty, Ct));

        ex.Message.ShouldBe("The input is not UTF-8 (byte 0xFC); JSON text must be UTF-8.");
        ex.LineNumber.ShouldBe(1);
        ex.BytePositionInLine.ShouldBe(12);
    }

    [Theory]
    [InlineData(new byte[] { (byte)'"', 0xE9, (byte)'"' }, 2)]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'"', (byte)'a', 0xC3 }, 3)]
    [InlineData(new byte[] { (byte)'"', 0xED, 0xA0, 0x80, (byte)'"' }, 2)]
    public async Task Validate_reports_input_that_is_not_utf8(byte[] input, long position)
    {
        var result = await JsonTools.ValidateAsync(new MemoryStream(input), Ct);

        result.IsValid.ShouldBeFalse();
        result.Line.ShouldBe(1);
        result.Position.ShouldBe(position);
        result.Error.ShouldStartWith("The input is not UTF-8");
    }

    [Fact]
    public void Describe_without_a_position_omits_it()
    {
        var result = new JsonValidationResult(false, JsonValueKind.Undefined, "broken", null, null);

        result.Describe().ShouldBe("invalid JSON: broken");
    }
}
