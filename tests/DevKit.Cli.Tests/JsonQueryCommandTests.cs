namespace DevKit.Cli.Tests;

public sealed class JsonQueryCommandTests
{
    private const string Orders = """
        {
          "customer": { "name": "Zoë", "tags": ["vip", "<b>"] },
          "orders": [
            { "id": 7, "total": 12.50, "items": [{ "sku": "A-1" }, { "sku": "B-2" }] },
            { "id": 8, "total": 3, "items": [{ "sku": "C-3" }], "note": null }
          ]
        }
        """;

    [Fact]
    public async Task Prints_each_match_as_compact_json_on_its_own_line()
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$.orders[*].id");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("7\n8\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$.customer.name", "\"Zoë\"\n")]
    [InlineData("$['customer']['tags'][-1]", "\"<b>\"\n")]
    [InlineData("$.customer.tags", "[\"vip\",\"<b>\"]\n")]
    [InlineData("$..sku", "\"A-1\"\n\"B-2\"\n\"C-3\"\n")]
    [InlineData("$.orders[0].total", "12.50\n")]
    [InlineData("$.orders[1].note", "null\n")]
    [InlineData("$.orders[-1].items[0]", "{\"sku\":\"C-3\"}\n")]
    [InlineData("$.customer.*", "\"Zoë\"\n[\"vip\",\"<b>\"]\n")]
    public async Task Supports_the_documented_path_syntax(string path, string expected)
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", path);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(expected);
    }

    [Fact]
    public async Task Reads_a_file()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("orders.json", Orders);

        var result = await CliHarness.RunAsync("json", "query", "$.customer.name", input);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("\"Zoë\"\n");
    }

    [Fact]
    public async Task A_dash_reads_standard_input()
    {
        var result = await CliHarness.RunWithInputAsync("[1, 2]", "json", "query", "$[1]", "-");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("2\n");
    }

    [Theory]
    [InlineData("--raw")]
    [InlineData("-r")]
    public async Task Raw_prints_strings_without_quotes_and_other_values_as_json(string option)
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$.customer.*", option);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("Zoë\n[\"vip\",\"<b>\"]\n");
    }

    [Fact]
    public async Task Raw_prints_line_breaks_and_quotes_inside_strings_as_they_are()
    {
        var result = await CliHarness.RunWithInputAsync("""{"text": "say \"hi\"\nbye\ttab"}""", "json", "query", "$.text", "--raw");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("say \"hi\"\nbye\ttab\n");
    }

    [Fact]
    public async Task First_prints_only_the_first_match()
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$..sku", "--first", "--raw");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("A-1\n");
    }

    [Fact]
    public async Task No_match_exits_with_1_and_says_so_on_stderr()
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$.orders[5]");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("no match: $.orders[5] selects nothing in standard input\n");
    }

    [Fact]
    public async Task No_match_in_a_file_names_the_file()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("empty.json", """{"items": []}""");

        var result = await CliHarness.RunAsync("json", "query", "$.items[*]", input, "--first");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe($"no match: $.items[*] selects nothing in {input}\n");
    }

    [Fact]
    public async Task Output_option_writes_the_matches_to_a_file()
    {
        using var temp = new TempDirectory();
        var output = temp.PathOf("skus.txt");

        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$..sku", "-r", "-o", output);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBeEmpty();
        File.ReadAllText(output).ShouldBe("A-1\nB-2\nC-3\n");
    }

    [Fact]
    public async Task No_match_leaves_the_output_file_untouched()
    {
        using var temp = new TempDirectory();
        var output = temp.Write("out.txt", "previous result\n");

        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", "$.missing", "--output", output);

        result.ExitCode.ShouldBe(1);
        File.ReadAllText(output).ShouldBe("previous result\n");
        Directory.GetFiles(temp.Root).ShouldBe([output]);
    }

    [Theory]
    [InlineData("$.orders[0", "invalid path '$.orders[0' at column 11: expected ']' to close the '[' at column 9.")]
    [InlineData("$.content-type", "invalid path '$.content-type' at column 10: expected . or [ to start the next step, found '-'; names with other characters go in brackets and quotes, as in ['content-type'].")]
    [InlineData(".orders", "invalid path '.orders' at column 1: a path starts with $, the root, as in $.orders.")]
    [InlineData("$[?@.id]", "invalid path '$[?@.id]' at column 3: filter expressions ([?...]) are not supported.")]
    [InlineData("$['a\\q']", "invalid path '$['a\\q']' at column 5: invalid escape \\q; use \\', \\\\, \\/, \\b, \\f, \\n, \\r, \\t or \\uXXXX.")]
    [InlineData("$['it\\\"s']", "invalid path '$['it\\\"s']' at column 6: \\\" is not an escape between single quotes; write \" without the backslash.")]
    [InlineData("", "invalid path '' at column 1: the path is empty; a path starts with $, the root, as in $.name.")]
    public async Task An_invalid_path_is_a_usage_error_that_names_the_column(string path, string error)
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query", path);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"error: {error}\nRun 'devkit json query --help' for usage.\n");
    }

    [Fact]
    public async Task The_path_is_required()
    {
        var result = await CliHarness.RunWithInputAsync(Orders, "json", "query");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldContain("Required argument 'path' missing");
        result.Stderr.ShouldEndWith("Run 'devkit json query --help' for usage.\n");
    }

    [Fact]
    public async Task Invalid_json_exits_with_1_and_reports_the_position()
    {
        var result = await CliHarness.RunWithInputAsync("{\n  \"a\": [1, 2,]\n}", "json", "query", "$.a");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith("error: invalid JSON at line 2, position ");
    }

    [Fact]
    public async Task Input_that_is_not_utf8_exits_with_1()
    {
        byte[] latin1 = [.. "{\"name\":\"Jos"u8.ToArray(), 0xE9, .. "\"}"u8.ToArray()];

        var result = await CliHarness.RunAsync(["json", "query", "$.name"], latin1);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: invalid JSON at line 1, position 13: The input is not UTF-8 (byte 0xE9); JSON text must be UTF-8.\n");
    }

    [Fact]
    public async Task A_string_with_an_unpaired_surrogate_escape_exits_with_1()
    {
        var result = await CliHarness.RunWithInputAsync("""{"bad": "\ud800"}""", "json", "query", "$.bad", "--raw");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: A selected value holds a string with an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.\n");
    }

    [Fact]
    public async Task Missing_input_file_is_an_io_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunAsync("json", "query", "$", temp.PathOf("missing.json"));

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldContain("missing.json");
    }

    [Fact]
    public async Task Omitting_input_at_an_interactive_terminal_is_a_usage_error()
    {
        var result = await CliHarness.RunAsync("json", "query", "$");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: no input: pass a file path, or pipe data to standard input");
    }

    [Fact]
    public async Task Cancelling_returns_exit_code_130_and_prints_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await CliHarness.RunAsync(["json", "query", "$..*"], "[1, 2, 3]"u8.ToArray(), cancelled.Token);

        result.ExitCode.ShouldBe(130);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: cancelled\n");
    }
}
