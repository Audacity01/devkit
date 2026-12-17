using System.Text;
using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

/// <summary><see cref="JsonTools.CheckFormatAsync"/>: whether a document is already what <c>json format</c> writes.</summary>
public sealed class JsonFormatCheckTests
{
    private const string Formatted = "{\n  \"a\": 1,\n  \"b\": [\n    true\n  ]\n}\n";

    private static Task<JsonFormatCheckResult> CheckAsync(string text, JsonFormatOptions? options = null) =>
        JsonTools.CheckFormatAsync(FromText(text), options ?? JsonFormatOptions.Pretty, Ct);

    [Fact]
    public async Task Formatted_text_passes()
    {
        var result = await CheckAsync(Formatted);

        result.IsFormatted.ShouldBeTrue();
        result.FirstDifferentLine.ShouldBeNull();
    }

    [Theory]
    [InlineData("{\"a\": 1, \"b\": [true]}\n", 1)]
    [InlineData("{\n  \"a\":1,\n  \"b\": [\n    true\n  ]\n}\n", 2)]
    [InlineData("{\n  \"a\": 1,\n  \"b\": [\n      true\n  ]\n}\n", 4)]
    [InlineData("{\n  \"a\": 1,\n  \"b\": [\n    true\n  ]\n}", 6)] // no final line break
    [InlineData("{\n  \"a\": 1,\n  \"b\": [\n    true\n  ]\n}\n\n", 7)] // an extra blank line
    public async Task Unformatted_text_reports_the_first_line_that_differs(string text, long line)
    {
        var result = await CheckAsync(text);

        result.IsFormatted.ShouldBeFalse();
        result.FirstDifferentLine.ShouldBe(line);
    }

    [Fact]
    public async Task Crlf_line_endings_and_a_byte_order_mark_do_not_count()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Formatted.Replace("\n", "\r\n", StringComparison.Ordinal))).ToArray();

        var result = await JsonTools.CheckFormatAsync(new MemoryStream(bytes), JsonFormatOptions.Pretty, Ct);

        result.IsFormatted.ShouldBeTrue();
    }

    [Fact]
    public async Task Utf16_jsonc_is_compared_as_text()
    {
        var text = "{\n  // the café\n  \"a\": 1\n}\n";
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();

        var result = await JsonTools.CheckFormatAsync(new MemoryStream(bytes), JsonFormatOptions.Pretty with { Syntax = JsonSyntax.Jsonc }, Ct);

        result.IsFormatted.ShouldBeTrue();
    }

    [Theory]
    [InlineData(4, "{\n    \"a\": 1\n}\n", true)]
    [InlineData(2, "{\n    \"a\": 1\n}\n", false)]
    public async Task The_indent_size_counts(int indent, string text, bool formatted)
    {
        var result = await CheckAsync(text, new JsonFormatOptions { IndentSize = indent });

        result.IsFormatted.ShouldBe(formatted);
    }

    [Fact]
    public async Task Jsonc_keeps_its_comments_and_loses_its_trailing_commas()
    {
        var options = JsonFormatOptions.Pretty with { Syntax = JsonSyntax.Jsonc };

        (await CheckAsync("{\n  \"a\": 1 // one\n}\n", options)).IsFormatted.ShouldBeTrue();
        (await CheckAsync("{\n  \"a\": 1, // one\n}\n", options)).FirstDifferentLine.ShouldBe(2);
    }

    [Fact]
    public async Task Invalid_json_throws_as_format_does()
    {
        await Should.ThrowAsync<JsonException>(() => CheckAsync("{\"a\": }"));
    }

    [Fact]
    public async Task An_unpaired_surrogate_escape_throws_as_format_does()
    {
        await Should.ThrowAsync<FormatException>(() => CheckAsync("[\"\\ud800\"]\n"));
    }
}
