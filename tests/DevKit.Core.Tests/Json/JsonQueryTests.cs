using System.Text;
using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsonQueryTests
{
    private static readonly JsonQueryOptions s_json = new();
    private static readonly JsonQueryOptions s_raw = new() { Raw = true };

    [Fact]
    public async Task Writes_each_match_as_compact_json_on_its_own_line()
    {
        var (output, count) = await QueryAsync("""{ "a": [ 1, { "b": [ true, null ] }, "x" ] }""", "$.a[*]", s_json);

        output.ShouldBe("1\n{\"b\":[true,null]}\n\"x\"\n");
        count.ShouldBe(3);
    }

    [Fact]
    public async Task Json_output_keeps_readable_characters_and_numbers_as_written()
    {
        var (output, _) = await QueryAsync("""{"s": "café <b> & 'q' +", "n": 1.50E+2, "e": "a\"b\\c\nd\u0007"}""", "$.*", s_json);

        output.ShouldBe("\"café <b> & 'q' +\"\n1.50E+2\n\"a\\\"b\\\\c\\nd\\u0007\"\n");
    }

    [Fact]
    public async Task Raw_writes_strings_as_plain_text_and_other_values_as_json()
    {
        const string Json = """["a\"b\\c", "é\n☕", "😀", "", 1.50E+2, {"k": "v"}, ["w"], null, true]""";

        var (output, count) = await QueryAsync(Json, "$[*]", s_raw);

        output.ShouldBe("a\"b\\c\né\n☕\n😀\n\n1.50E+2\n{\"k\":\"v\"}\n[\"w\"]\nnull\ntrue\n");
        count.ShouldBe(9);
    }

    [Fact]
    public async Task FirstOnly_stops_after_the_first_match()
    {
        var (output, count) = await QueryAsync("""[{"id": 1}, {"id": 2}, {"id": 3}]""", "$..id", new JsonQueryOptions { FirstOnly = true });

        output.ShouldBe("1\n");
        count.ShouldBe(1);
    }

    [Fact]
    public async Task FirstOnly_combines_with_raw()
    {
        var (output, _) = await QueryAsync("""["x", "y"]""", "$[*]", new JsonQueryOptions { Raw = true, FirstOnly = true });

        output.ShouldBe("x\n");
    }

    [Fact]
    public async Task No_match_writes_nothing_and_returns_zero()
    {
        var (output, count) = await QueryAsync("""{"a": 1}""", "$.b", s_json);

        output.ShouldBeEmpty();
        count.ShouldBe(0);
    }

    [Fact]
    public async Task Output_larger_than_the_buffer_is_written_completely_and_in_order()
    {
        var values = Enumerable.Range(0, 30_000).Select(i => $"value-{i:D6}").ToArray();
        var json = "[" + string.Join(',', values.Select(v => $"\"{v}\"")) + "]";
        var output = new CountingStream();

        var count = await JsonTools.QueryAsync(FromText(json), output, JsonPath.Parse("$[*]"), s_raw, Ct);

        count.ShouldBe(values.Length);
        ToText(output).ShouldBe(string.Join('\n', values) + "\n");
        output.Writes.ShouldBeGreaterThan(1);
        output.Writes.ShouldBeLessThan(20);
    }

    [Fact]
    public async Task Accepts_a_utf8_byte_order_mark()
    {
        var input = new MemoryStream([0xEF, 0xBB, 0xBF, .. """{"a":"b"}"""u8.ToArray()]);
        var output = new MemoryStream();

        await JsonTools.QueryAsync(input, output, JsonPath.Parse("$.a"), s_json, Ct);

        ToText(output).ShouldBe("\"b\"\n");
    }

    [Fact]
    public async Task Reads_input_that_arrives_in_small_pieces()
    {
        var output = new MemoryStream();

        await JsonTools.QueryAsync(new TrickleStream(Encoding.UTF8.GetBytes("""{"name": "Zoë"}"""), 3), output, JsonPath.Parse("$.name"), s_raw, Ct);

        ToText(output).ShouldBe("Zoë\n");
    }

    [Theory]
    [InlineData("{\"a\": 1,}")]
    [InlineData("")]
    [InlineData("{} {}")]
    [InlineData("// comment\n{}")]
    public async Task Invalid_json_throws_a_json_exception(string json)
    {
        await Should.ThrowAsync<JsonException>(() => QueryAsync(json, "$", s_json));
    }

    [Fact]
    public async Task Input_that_is_not_utf8_throws_a_json_exception()
    {
        byte[] latin1 = [.. "{\"name\":\"Jos"u8.ToArray(), 0xE9, .. "\"}"u8.ToArray()];

        var ex = await Should.ThrowAsync<JsonException>(
            () => JsonTools.QueryAsync(new MemoryStream(latin1), new MemoryStream(), JsonPath.Parse("$.name"), s_raw, Ct));

        ex.Message.ShouldBe("The input is not UTF-8 (byte 0xE9); JSON text must be UTF-8.");
    }

    [Theory]
    [InlineData("$[*]", false)]
    [InlineData("$[*]", true)]
    [InlineData("$", false)]
    [InlineData("$[1]", true)]
    public async Task A_selected_string_with_an_unpaired_surrogate_escape_is_a_format_error(string path, bool raw)
    {
        var ex = await Should.ThrowAsync<FormatException>(
            () => QueryAsync("""["ok", "\ud800", "\udc00x"]""", path, new JsonQueryOptions { Raw = raw }));

        ex.Message.ShouldBe(
            "A selected value holds a string with an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.");
        ex.InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task An_unpaired_surrogate_escape_outside_the_matches_does_not_matter()
    {
        var (output, _) = await QueryAsync("""["ok", "\ud800"]""", "$[0]", s_json);

        output.ShouldBe("\"ok\"\n");
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => JsonTools.QueryAsync(FromText("[1]"), new MemoryStream(), JsonPath.Parse("$[*]"), s_json, cancelled.Token));
    }

    [Fact]
    public async Task Arguments_must_not_be_null()
    {
        var path = JsonPath.Parse("$");

        await Should.ThrowAsync<ArgumentNullException>(() => JsonTools.QueryAsync(null!, new MemoryStream(), path, s_json, Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonTools.QueryAsync(FromText("1"), null!, path, s_json, Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonTools.QueryAsync(FromText("1"), new MemoryStream(), null!, s_json, Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => JsonTools.QueryAsync(FromText("1"), new MemoryStream(), path, null!, Ct));
    }

    [Fact]
    public void Options_default_to_json_output_and_every_match()
    {
        var options = new JsonQueryOptions();

        options.Raw.ShouldBeFalse();
        options.FirstOnly.ShouldBeFalse();
    }

    private static async Task<(string Output, int Count)> QueryAsync(string json, string path, JsonQueryOptions options)
    {
        var output = new MemoryStream();
        var count = await JsonTools.QueryAsync(FromText(json), output, JsonPath.Parse(path), options, Ct);
        return (ToText(output), count);
    }

    /// <summary>A memory stream that counts the writes it receives.</summary>
    private sealed class CountingStream : MemoryStream
    {
        public int Writes { get; private set; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes++;
            return base.WriteAsync(buffer, cancellationToken);
        }
    }
}
