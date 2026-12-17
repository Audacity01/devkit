using System.Text;

namespace DevKit.Cli.Tests;

/// <summary>JSON with comments: read automatically for .NET's JSONC file names, or with <c>--jsonc</c>.</summary>
public sealed class JsoncCommandTests
{
    // What `dotnet new webapi --auth SingleOrg` writes, shortened.
    private const string Appsettings = """
        {
        /*
        The following identity settings need to be configured
        before the project can be successfully executed.
        */
          "AzureAd": {
            "Instance": "https://login.microsoftonline.com/",
            "ClientId": "11111111-1111-1111-11111111111111111",
          },
          "AllowedHosts": "*" // any host
        }
        """;

    private const string FormattedAppsettings = """
        {
          /*
          The following identity settings need to be configured
          before the project can be successfully executed.
          */
          "AzureAd": {
            "Instance": "https://login.microsoftonline.com/",
            "ClientId": "11111111-1111-1111-11111111111111111"
          },
          "AllowedHosts": "*" // any host
        }

        """;

    private const string JsoncHint = " It is valid JSONC, though: --jsonc allows comments and trailing commas.";

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [InlineData("AppSettings.Production.JSON")]
    [InlineData("Properties/launchSettings.json")]
    [InlineData("tsconfig.jsonc")]
    public async Task Files_that_dotnet_reads_as_jsonc_are_validated_as_jsonc(string name)
    {
        using var temp = new TempDirectory();
        var path = temp.Write(name, Appsettings);

        var result = await CliHarness.RunAsync("json", "validate", path);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"{path}: valid JSONC (object)\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("my-appsettings.json")]
    [InlineData("appsettings.json.bak")]
    public async Task Other_files_stay_strict_and_the_error_points_to_jsonc(string name)
    {
        using var temp = new TempDirectory();
        var path = temp.Write(name, Appsettings);

        var result = await CliHarness.RunAsync("json", "validate", path);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe($"{path}: invalid JSON at line 2, position 1: '/' is invalid after a value. Expected either ',', '}}', or ']'.{JsoncHint}\n");
    }

    [Fact]
    public async Task The_jsonc_option_reads_any_file_and_standard_input_as_jsonc()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("settings.json", Appsettings);

        var file = await CliHarness.RunAsync("json", "validate", "--jsonc", path);
        var stdin = await CliHarness.RunWithInputAsync(Appsettings, "json", "validate", "--jsonc");

        file.ExitCode.ShouldBe(0);
        file.Stdout.ShouldBe($"{path}: valid JSONC (object)\n");
        stdin.ExitCode.ShouldBe(0);
        stdin.Stdout.ShouldBe("-: valid JSONC (object)\n");
    }

    [Fact]
    public async Task Validate_reports_every_key_that_dotnet_would_reject_with_exit_code_1()
    {
        using var temp = new TempDirectory();
        var good = temp.Write("appsettings.json", Appsettings);
        var bad = temp.Write(
            "appsettings.Production.json",
            "{\n  \"Logging\": {\"LogLevel\": {\"Default\": \"Warning\"}},\n  \"logging\": {\"loglevel\": {\"default\": \"Error\"}},\n  \"AllowedHosts\": \"a\",\n  \"AllowedHosts\": \"b\",\n}\n");

        var result = await CliHarness.RunAsync("json", "validate", good, bad);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe($"{good}: valid JSONC (object)\n");
        result.Stderr.ShouldBe(
            $"{bad}: invalid configuration at line 3, position 28: A duplicate key 'logging:loglevel:default' was found; it is already set at line 2 as 'Logging:LogLevel:Default' (keys ignore case).\n"
            + $"{bad}: invalid configuration at line 5, position 3: A duplicate key 'AllowedHosts' was found; it is already set at line 4.\n");
    }

    [Theory]
    [InlineData("tsconfig.jsonc")]
    [InlineData("Properties/launchSettings.json")]
    [InlineData("settings.json", "--jsonc")]
    public async Task Only_appsettings_files_are_checked_as_configuration(string name, string? option = null)
    {
        using var temp = new TempDirectory();
        var path = temp.Write(name, "{\"paths\": {\"@App/*\": [\"a\"], \"@app/*\": [\"b\"],}} // keys that differ in case");
        string[] args = option is null ? ["json", "validate", path] : ["json", "validate", option, path];

        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(0, result.Stderr);
        result.Stdout.ShouldBe($"{path}: valid JSONC (object)\n");
    }

    [Fact]
    public async Task Other_jsonc_files_may_have_any_top_level_value()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("list.jsonc", "// a list\n[1, 2,]");

        var result = await CliHarness.RunAsync("json", "validate", path);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"{path}: valid JSONC (array)\n");
    }

    [Fact]
    public async Task Following_the_hint_validates_the_file()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("config.json", "[1, 2,]");

        var strict = await CliHarness.RunAsync("json", "validate", path);
        var jsonc = await CliHarness.RunAsync("json", "validate", "--jsonc", path);

        strict.ExitCode.ShouldBe(1);
        strict.Stderr.ShouldBe($"{path}: invalid JSON at line 1, position 7: The JSON array contains a trailing comma at the end.{JsoncHint}\n");
        jsonc.ExitCode.ShouldBe(0);
        jsonc.Stdout.ShouldBe($"{path}: valid JSONC (array)\n");
    }

    [Fact]
    public async Task Validate_reports_a_top_level_that_is_not_an_object_and_syntax_errors()
    {
        using var temp = new TempDirectory();
        var array = temp.Write("appsettings.json", "// a list\n[1, 2,]\n");
        var broken = temp.Write("launchSettings.json", "{\n  \"profiles\": { /* open\n");

        var result = await CliHarness.RunAsync("json", "validate", array, broken);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"{array}: invalid configuration at line 2, position 1: Top-level JSON element must be an object. Instead, 'Array' was found.\n"
            + $"{broken}: invalid JSONC at line 2, position 17: Expected end of comment, but instead reached end of data.\n");
    }

    [Fact]
    public async Task Validate_reads_utf16_with_a_byte_order_mark_and_reports_bytes_that_are_not_text()
    {
        using var temp = new TempDirectory();
        var utf16 = temp.WriteBytes("appsettings.json", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Appsettings)]);
        var latin1 = temp.WriteBytes("appsettings.Staging.json", [.. "{\"City\": \"M"u8.ToArray(), 0xFC, .. "nchen\"}"u8.ToArray()]);

        var result = await CliHarness.RunAsync("json", "validate", utf16, latin1);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe($"{utf16}: valid JSONC (object)\n");
        result.Stderr.ShouldBe(
            $"{latin1}: invalid JSONC at line 1, position 12: The input is not UTF-8 (byte 0xFC); JSONC text must be UTF-8, or UTF-16 or UTF-32 with a byte-order mark.\n");
    }

    [Fact]
    public async Task Format_keeps_the_comments_and_can_rewrite_the_file_in_place()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("appsettings.json", Appsettings);

        var result = await CliHarness.RunAsync("json", "format", path, "-o", path);

        result.ExitCode.ShouldBe(0);
        temp.Read("appsettings.json").ShouldBe(FormattedAppsettings);
    }

    [Fact]
    public async Task Minify_leaves_out_comments_and_trailing_commas()
    {
        var result = await CliHarness.RunWithInputAsync(Appsettings, "json", "minify", "--jsonc");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "{\"AzureAd\":{\"Instance\":\"https://login.microsoftonline.com/\",\"ClientId\":\"11111111-1111-1111-11111111111111111\"},\"AllowedHosts\":\"*\"}\n");
    }

    [Fact]
    public async Task Query_reads_jsonc()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("appsettings.json", Appsettings);

        var result = await CliHarness.RunAsync("json", "query", "$.AzureAd.Instance", path, "--raw");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("https://login.microsoftonline.com/\n");
    }

    [Fact]
    public async Task Diff_reads_each_side_in_its_own_dialect()
    {
        using var temp = new TempDirectory();
        var left = temp.Write("appsettings.json", Appsettings);
        var right = temp.Write("expected.json", """{"AzureAd": {"Instance": "https://login.microsoftonline.com/", "ClientId": "x"}, "AllowedHosts": "*"}""");

        var result = await CliHarness.RunAsync("json", "diff", left, right);
        var both = await CliHarness.RunWithInputAsync("[1, /* two */ 2,]", "json", "diff", "--jsonc", "-", right);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe("~ $.AzureAd.ClientId \"11111111-1111-1111-11111111111111111\" -> \"x\"\n");
        both.ExitCode.ShouldBe(1);
        both.Stdout.ShouldBe($"~ $ [1,2] -> {{\"AzureAd\":{{\"Instance\":\"https://login.microsoftonline.com/\",\"ClientId\":\"x\"}},\"AllowedHosts\":\"*\"}}\n");
    }

    [Fact]
    public async Task Errors_in_jsonc_input_say_jsonc()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("appsettings.json", "{\"a\": 1,,}");

        var format = await CliHarness.RunAsync("json", "format", path);
        var query = await CliHarness.RunAsync("json", "query", "$.a", path);
        var diff = await CliHarness.RunAsync("json", "diff", path, path);

        foreach (var result in new[] { format, query })
        {
            result.ExitCode.ShouldBe(1);
            result.Stderr.ShouldBe("error: invalid JSONC at line 1, position 9: ',' is an invalid start of a property name. Expected a '\"'.\n");
        }

        diff.ExitCode.ShouldBe(1);
        diff.Stderr.ShouldBe($"error: {path}: invalid JSONC at line 1, position 9: ',' is an invalid start of a property name. Expected a '\"'.\n");
    }

    [Fact]
    public async Task Strict_json_that_is_valid_jsonc_points_to_the_option_in_every_command()
    {
        const string Input = "{\"a\": 1, // one\n}";
        using var temp = new TempDirectory();
        var empty = temp.Write("empty.json", "{}");

        var format = await CliHarness.RunWithInputAsync(Input, "json", "format");
        var minify = await CliHarness.RunWithInputAsync(Input, "json", "minify");
        var query = await CliHarness.RunWithInputAsync(Input, "json", "query", "$.a");
        var diff = await CliHarness.RunWithInputAsync(Input, "json", "diff", "-", "-", "--json");
        var diffOneSide = await CliHarness.RunWithInputAsync(Input, "json", "diff", "-", empty);

        foreach (var result in new[] { format, minify, query })
        {
            result.ExitCode.ShouldBe(1);
            result.Stderr.ShouldBe($"error: invalid JSON at line 1, position 10: '/' is an invalid start of a property name. Expected a '\"'.{JsoncHint}\n");
        }

        diff.ExitCode.ShouldBe(2); // both sides standard input
        diffOneSide.ExitCode.ShouldBe(1);
        diffOneSide.Stderr.ShouldBe($"error: -: invalid JSON at line 1, position 10: '/' is an invalid start of a property name. Expected a '\"'.{JsoncHint}\n");
    }

    [Fact]
    public async Task Strict_json_errors_that_jsonc_would_not_fix_get_no_hint()
    {
        var result = await CliHarness.RunWithInputAsync("{\"a\": tru}", "json", "format");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldNotContain("JSONC");
    }

    [Fact]
    public async Task Format_and_minify_report_an_unpaired_surrogate_escape_instead_of_crashing()
    {
        var strict = await CliHarness.RunWithInputAsync("""{"a": "\ud800"}""", "json", "format");
        var jsonc = await CliHarness.RunWithInputAsync("""{"a": "\ud800"} // c""", "json", "minify", "--jsonc");

        foreach (var result in new[] { strict, jsonc })
        {
            result.ExitCode.ShouldBe(1);
            result.Stdout.ShouldBeEmpty();
            result.Stderr.ShouldBe("error: A string has an unpaired surrogate escape such as \\uD800, which is not valid Unicode text.\n");
        }
    }
}
