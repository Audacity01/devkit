namespace DevKit.Cli.Tests;

public sealed class JsonCommandTests
{
    [Fact]
    public async Task Format_reads_stdin_and_writes_stdout()
    {
        var result = await CliHarness.RunWithInputAsync("""{"name":"café","n":[1,2]}""", "json", "format");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("{\n  \"name\": \"café\",\n  \"n\": [\n    1,\n    2\n  ]\n}\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Format_reads_a_file_and_writes_the_output_file()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("in.json", """{"a":{"b":true}}""");
        var output = temp.PathOf("out.json");

        var result = await CliHarness.RunAsync("json", "format", input, "--indent", "4", "-o", output);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBeEmpty();
        File.ReadAllText(output).ShouldBe("{\n    \"a\": {\n        \"b\": true\n    }\n}\n");
    }

    [Fact]
    public async Task Format_can_rewrite_a_file_in_place()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("data.json", """[1, 2,   3]""");

        var result = await CliHarness.RunAsync("json", "minify", path, "--output", path);

        result.ExitCode.ShouldBe(0);
        File.ReadAllText(path).ShouldBe("[1,2,3]\n");
        Directory.GetFiles(temp.Root).ShouldBe([path]);
    }

    [Fact]
    public async Task Invalid_json_fails_with_a_position_and_leaves_no_output_file()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("bad.json", "{\n  \"a\": [1, 2,]\n}");
        var output = temp.PathOf("out.json");

        var result = await CliHarness.RunAsync("json", "format", input, "-o", output);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldStartWith("error: invalid JSON at line 2, position ");
        File.Exists(output).ShouldBeFalse();
        Directory.GetFiles(temp.Root).ShouldBe([input]);
    }

    [Fact]
    public async Task Missing_input_file_is_an_io_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunAsync("json", "format", temp.PathOf("missing.json"));

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldContain("missing.json");
    }

    [Fact]
    public async Task Output_into_a_missing_directory_is_an_io_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunWithInputAsync("{}", "json", "format", "-o", temp.PathOf("no/such/dir/out.json"));

        result.ExitCode.ShouldBe(3);
    }

    [Fact]
    public async Task Omitting_input_at_an_interactive_terminal_is_a_usage_error()
    {
        var result = await CliHarness.RunAsync("json", "format");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: no input: pass a file path, or pipe data to standard input");
    }

    [Fact]
    public async Task Validate_reports_each_file_and_fails_if_any_is_invalid()
    {
        using var temp = new TempDirectory();
        var good = temp.Write("good.json", """{"ok":true}""");
        var bad = temp.Write("bad.json", "[1,");

        var result = await CliHarness.RunAsync("json", "validate", good, bad);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe($"{good}: valid JSON (object)\n");
        result.Stderr.ShouldStartWith($"{bad}: invalid JSON at line 1, position 3: ");
    }

    [Fact]
    public async Task Validate_reads_stdin_by_default()
    {
        var result = await CliHarness.RunWithInputAsync("[]", "json", "validate");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("-: valid JSON (array)\n");
    }

    [Fact]
    public async Task Input_that_is_not_utf8_is_invalid_not_silently_replaced()
    {
        byte[] latin1 = [.. "{\"name\":\"Jos"u8.ToArray(), 0xE9, .. "\"}"u8.ToArray()];

        var validate = await CliHarness.RunAsync(["json", "validate"], latin1);
        var format = await CliHarness.RunAsync(["json", "format"], latin1);

        validate.ExitCode.ShouldBe(1);
        validate.Stderr.ShouldBe(
            "-: invalid JSON at line 1, position 13: The input is not UTF-8 (byte 0xE9); JSON text must be UTF-8.\n");
        format.ExitCode.ShouldBe(1);
        format.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task Format_check_passes_a_formatted_file_and_writes_nothing()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("data.json", "{\r\n  \"a\": [\r\n    1\r\n  ]\r\n}\r\n");

        var result = await CliHarness.RunAsync("json", "format", "--check", path);

        result.ExitCode.ShouldBe(0, result.Stderr);
        result.Stdout.ShouldBe($"{path}: formatted\n");
        result.Stderr.ShouldBeEmpty();
        Directory.GetFiles(temp.Root).ShouldBe([path]);
    }

    [Fact]
    public async Task Format_check_fails_on_an_unformatted_file_and_leaves_it_unchanged()
    {
        using var temp = new TempDirectory();
        const string Text = "{\n  \"a\": [1]\n}\n";
        var path = temp.Write("data.json", Text);

        var result = await CliHarness.RunAsync("json", "format", path, "--check");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"{path}: not formatted; first difference at line 2\n");
        temp.Read("data.json").ShouldBe(Text);
    }

    [Fact]
    public async Task Format_check_reads_stdin_and_honours_indent_and_jsonc()
    {
        var indented = await CliHarness.RunWithInputAsync("[\n    1\n]\n", "json", "format", "--check", "--indent", "4");
        var jsonc = await CliHarness.RunWithInputAsync("{\n  \"a\": 1 // one\n}\n", "json", "format", "--check", "--jsonc");
        var strict = await CliHarness.RunWithInputAsync("{\n  \"a\": 1 // one\n}\n", "json", "format", "--check");

        indented.ExitCode.ShouldBe(0, indented.Stderr);
        indented.Stdout.ShouldBe("-: formatted\n");
        jsonc.ExitCode.ShouldBe(0, jsonc.Stderr);
        strict.ExitCode.ShouldBe(1);
        strict.Stderr.ShouldContain("It is valid JSONC, though: --jsonc allows comments and trailing commas.");
    }

    [Fact]
    public async Task Format_check_with_an_output_file_is_a_usage_error()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("data.json", "[]\n");

        var result = await CliHarness.RunAsync("json", "format", path, "--check", "-o", temp.PathOf("out.json"));

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: --check only reports, so it cannot be combined with -o/--output.\n");
        Directory.GetFiles(temp.Root).ShouldBe([path]);
    }
}
