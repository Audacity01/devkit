using System.Text;
using System.Text.Json;

namespace DevKit.Cli.Tests;

public sealed class JsonDiffCommandTests
{
    private const string Left = """{"name":"devkit","version":1.0,"tags":["json","csv"],"owner":{"login":"ada","id":42},"draft":true}""";

    private const string Right = """
        {
          "version": 1,
          "owner": { "id": 42, "login": "grace" },
          "tags": ["json", "csv", "jwt"],
          "name": "devkit",
          "license": null
        }
        """;

    private const string ExpectedText = """
        - $.draft true
        + $.license null
        ~ $.owner.login "ada" -> "grace"
        + $.tags[2] "jwt"

        """;

    [Fact]
    public async Task Differences_are_printed_one_per_line_with_exit_code_1()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", Left);
        var right = temp.Write("right.json", Right);

        var result = await CliHarness.RunAsync("json", "diff", left, right);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(ExpectedText.ReplaceLineEndings("\n"));
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Equal_documents_exit_with_0_and_print_nothing()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", """{"b":[1,2.0,{"c":"é"}],"a":null}""");
        var right = temp.Write("right.json", "{\n  \"a\": null,\n  \"b\": [1.0, 2, { \"c\": \"\\u00e9\" }]\n}\n");

        var result = await CliHarness.RunAsync("json", "diff", left, right);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_file_on_both_sides_is_equal()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("data.json", Left);

        var result = await CliHarness.RunAsync("json", "diff", path, path);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task Windows_line_endings_and_a_byte_order_mark_are_not_differences()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", "{\n  \"a\": [1, 2]\n}\n");
        var right = temp.WriteBytes("right.json", [0xEF, 0xBB, 0xBF, .. "{\r\n  \"a\": [1, 2]\r\n}\r\n"u8.ToArray()]);

        var result = await CliHarness.RunAsync("json", "diff", left, right);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_left_side_can_be_standard_input()
    {
        using var temp = new TempDirectory();
        var right = temp.Write("right.json", Right);

        var result = await CliHarness.RunWithInputAsync(Left, "json", "diff", "-", right);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(ExpectedText.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task The_right_side_can_be_standard_input()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", Left);

        var result = await CliHarness.RunWithInputAsync(Right, "json", "diff", left, "-");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(ExpectedText.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Both_sides_from_standard_input_is_a_usage_error()
    {
        var result = await CliHarness.RunWithInputAsync("{}", "json", "diff", "-", "-");

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: only one of <left> and <right> can be - (standard input).\nRun 'devkit json diff --help' for usage.\n");
    }

    [Theory]
    [InlineData(new[] { "json", "diff" }, "error: Required argument 'left' missing for command: 'diff'.")]
    [InlineData(new[] { "json", "diff", "a.json" }, "error: Required argument 'right' missing for command: 'diff'.")]
    [InlineData(new[] { "json", "diff", "a.json", "b.json", "c.json" }, "error: Unrecognized command or argument 'c.json'.")]
    [InlineData(new[] { "json", "diff", "a.json", "b.json", "--jsn" }, "error: Unrecognized command or argument '--jsn'.")]
    public async Task Missing_or_extra_arguments_are_usage_errors(string[] args, string error)
    {
        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith(error);
        result.Stderr.ShouldEndWith("Run 'devkit json diff --help' for usage.\n");
    }

    [Fact]
    public async Task Json_output_is_an_array_of_op_path_left_right_objects()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", Left);
        var right = temp.Write("right.json", Right);

        var result = await CliHarness.RunAsync("json", "diff", left, right, "--json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldEndWith("]\n");
        using var document = JsonDocument.Parse(result.Stdout);
        var entries = document.RootElement.EnumerateArray().ToArray();
        entries.Select(e => (e.GetProperty("op").GetString(), e.GetProperty("path").GetString())).ShouldBe([
            ("removed", "$.draft"),
            ("added", "$.license"),
            ("changed", "$.owner.login"),
            ("added", "$.tags[2]"),
        ]);
        entries[0].GetProperty("left").GetBoolean().ShouldBeTrue();
        entries[0].TryGetProperty("right", out _).ShouldBeFalse();
        entries[1].TryGetProperty("left", out _).ShouldBeFalse();
        entries[1].GetProperty("right").ValueKind.ShouldBe(JsonValueKind.Null);
        entries[2].GetProperty("left").GetString().ShouldBe("ada");
        entries[2].GetProperty("right").GetString().ShouldBe("grace");
    }

    [Fact]
    public async Task Json_output_for_equal_documents_is_an_empty_array_and_exit_code_0()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync("[1, 2]", "json", "diff", "-", temp.Write("other.json", "[1.0,2e0]"), "--json");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("[]\n");
    }

    [Fact]
    public async Task Unicode_names_use_bracket_notation_and_stay_readable()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync(
            """{"café":{"名前":"Zoë"},"first name":"Ada"}""",
            "json", "diff", "-", temp.Write("other.json", """{"café":{"名前":"Zoe"},"first name":"Ada"}"""));

        result.ExitCode.ShouldBe(1);
        result.StdoutBytes.ShouldBe(Encoding.UTF8.GetBytes("~ $['café']['名前'] \"Zoë\" -> \"Zoe\"\n"));
    }

    [Fact]
    public async Task Large_numbers_are_compared_exactly()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync(
            """{"id":9007199254740993,"ratio":1.10,"big":1e400}""",
            "json", "diff", "-", temp.Write("other.json", """{"id":9007199254740992,"ratio":1.1,"big":1E+400}"""));

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe("~ $.id 9007199254740993 -> 9007199254740992\n");
    }

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    public async Task Invalid_json_names_the_input_and_exits_with_1(string side)
    {
        using var temp = new TempDirectory();
        var valid = temp.Write("valid.json", "{}");
        var invalid = temp.Write("invalid.json", "{\n  \"a\": [1, 2,]\n}");
        string[] args = side == "left" ? ["json", "diff", invalid, valid] : ["json", "diff", valid, invalid];

        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith($"error: {invalid}: invalid JSON at line 2, position ");
    }

    [Fact]
    public async Task Invalid_json_on_standard_input_is_named_dash()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync("[1,", "json", "diff", "-", temp.Write("other.json", "[1]"));

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith("error: -: invalid JSON at line 1, position 3: ");
    }

    [Fact]
    public async Task Input_that_is_not_utf8_is_invalid()
    {
        using var temp = new TempDirectory();
        byte[] latin1 = [.. "{\"name\":\"Jos"u8.ToArray(), 0xE9, .. "\"}"u8.ToArray()];

        var result = await CliHarness.RunAsync(["json", "diff", "-", temp.Write("other.json", "{}")], latin1);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: -: invalid JSON at line 1, position 13: The input is not UTF-8 (byte 0xE9); JSON text must be UTF-8.\n");
    }

    [Fact]
    public async Task Repeated_property_names_cannot_be_compared_and_the_error_says_where()
    {
        using var temp = new TempDirectory();
        const string Json = """{"items":[{"id":1,"id":2}]}""";

        var validate = await CliHarness.RunWithInputAsync(Json, "json", "validate");
        var result = await CliHarness.RunWithInputAsync(Json, "json", "diff", temp.Write("other.json", "{}"), "-");

        // json validate accepts the document, so json diff must not call it invalid JSON.
        validate.ExitCode.ShouldBe(0);
        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: -: The object at $.items[0] has the property name \"id\" more than once, so it cannot be compared.\n");
    }

    [Fact]
    public async Task An_unpaired_surrogate_escape_cannot_be_compared_and_the_error_names_the_file()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("left.json", """{"names":["ok","\ud800"]}""");

        var result = await CliHarness.RunAsync("json", "diff", left, temp.Write("right.json", "{}"));

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"error: {left}: The string at $.names[1] has an unpaired surrogate escape such as \\ud800; it is not valid Unicode text.\n");
    }

    [Fact]
    public async Task Type_changes_and_arrays_of_different_lengths_are_reported_in_path_order()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync(
            """{"a":[1,2,3],"b":{"c":1},"d":"1","e":[]}""",
            "json", "diff", "-", temp.Write("other.json", """{"e":[{"f":null}],"d":1,"b":[1],"a":[1]}"""));

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe("""
            - $.a[1] 2
            - $.a[2] 3
            ~ $.b {"c":1} -> [1]
            ~ $.d "1" -> 1
            + $.e[0] {"f":null}

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_missing_file_is_an_io_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunAsync("json", "diff", temp.Write("left.json", "{}"), temp.PathOf("missing.json"));

        result.ExitCode.ShouldBe(3);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldContain("missing.json");
    }

    [Fact]
    public async Task Cancelling_returns_exit_code_130_and_prints_nothing()
    {
        using var temp = new TempDirectory();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await CliHarness.RunAsync(["json", "diff", "-", temp.Write("other.json", "[2]")], "[1]"u8.ToArray(), cancelled.Token);

        result.ExitCode.ShouldBe(130);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: cancelled\n");
    }
}
