namespace DevKit.Cli.Tests;

public sealed class CsvCommandTests
{
    private const string People = "name,city,note\r\nAda,London,\"likes \"\"maths\"\"\"\r\nLinus,Helsinki,\r\n";

    [Fact]
    public async Task To_json_converts_rfc4180_input()
    {
        var result = await CliHarness.RunWithInputAsync(People, "csv", "to-json", "--compact");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "[{\"name\":\"Ada\",\"city\":\"London\",\"note\":\"likes \\\"maths\\\"\"},{\"name\":\"Linus\",\"city\":\"Helsinki\",\"note\":\"\"}]\n");
    }

    [Fact]
    public async Task To_json_warns_about_renamed_headers()
    {
        var result = await CliHarness.RunWithInputAsync("id,id\n1,2\n", "csv", "to-json", "--compact");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("[{\"id\":\"1\",\"id_2\":\"2\"}]\n");
        result.Stderr.ShouldBe("warning: renamed column id -> id_2\n");
    }

    [Fact]
    public async Task To_json_rejects_ragged_rows_with_the_line_number()
    {
        var result = await CliHarness.RunWithInputAsync("a,b\n1,2\n3\n", "csv", "to-json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe("error: The record on line 3 has 1 field(s); the header has 2.\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task To_json_rejects_input_that_is_not_utf8_instead_of_replacing_characters(bool withBom)
    {
        byte[] latin1 = [.. "name,city\nJos"u8.ToArray(), 0xE9, .. ",M"u8.ToArray(), 0xFC, .. "nchen\n"u8.ToArray()];
        using var temp = new TempDirectory();
        var output = temp.PathOf("people.json");

        var result = await CliHarness.RunAsync(
            ["csv", "to-json", "-o", output], withBom ? [0xEF, 0xBB, 0xBF, .. latin1] : latin1);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: the input is not UTF-8 text; convert it first, for example with iconv -f WINDOWS-1252 -t UTF-8\n");
        File.Exists(output).ShouldBeFalse();
    }

    [Fact]
    public async Task To_json_writes_nothing_to_stdout_when_the_input_is_not_utf8()
    {
        var result = await CliHarness.RunAsync(["csv", "to-json"], [.. "name\nJos"u8.ToArray(), 0xE9, (byte)'\n']);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task From_json_reports_input_that_is_not_utf8_instead_of_crashing()
    {
        var result = await CliHarness.RunAsync(
            ["csv", "from-json"], [.. "[{\"a\":\"caf"u8.ToArray(), 0xE9, .. "\"}]"u8.ToArray()]);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: invalid JSON at line 1, position 11: The input is not UTF-8 (byte 0xE9); JSON text must be UTF-8.\n");
    }

    [Fact]
    public async Task Round_trip_through_files_preserves_the_csv()
    {
        using var temp = new TempDirectory();
        var csv = temp.Write("people.csv", People);
        var json = temp.PathOf("people.json");
        var back = temp.PathOf("back.csv");

        (await CliHarness.RunAsync("csv", "to-json", csv, "-o", json)).ExitCode.ShouldBe(0);
        (await CliHarness.RunAsync("csv", "from-json", json, "-o", back)).ExitCode.ShouldBe(0);

        File.ReadAllText(back).ShouldBe(People);
    }

    [Fact]
    public async Task From_json_honours_the_delimiter()
    {
        var result = await CliHarness.RunWithInputAsync("""[{"a":"x;y","b":2}]""", "csv", "from-json", "-d", ";");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("a;b\r\n\"x;y\";2\r\n");
    }

    [Fact]
    public async Task From_json_rejects_non_arrays()
    {
        var result = await CliHarness.RunWithInputAsync("""{"a":1}""", "csv", "from-json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe("error: Expected a JSON array of objects but the input is an object.\n");
    }

    [Fact]
    public async Task Stats_prints_a_table()
    {
        var result = await CliHarness.RunWithInputAsync("name\tcity\nAda\tLondon\nLinus\t\n", "csv", "stats", "-d", "tab");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "Rows:    2\n" +
            "Columns: 2\n" +
            "\n" +
            "  #  Column     Empty   Longest\n" +
            "  1  name           0         5\n" +
            "  2  city           1         6\n");
    }

    [Fact]
    public async Task Stats_of_an_empty_file_has_no_table()
    {
        var result = await CliHarness.RunWithInputAsync("", "csv", "stats");

        result.Stdout.ShouldBe("Rows:    0\nColumns: 0\n");
    }

    [Fact]
    public async Task Stats_can_print_json()
    {
        var result = await CliHarness.RunWithInputAsync("a,b\n1,\n", "csv", "stats", "--json");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("""
            {
              "rows": 1,
              "columns": [
                {
                  "name": "a",
                  "empty": 0,
                  "maxLength": 1
                },
                {
                  "name": "b",
                  "empty": 1,
                  "maxLength": 0
                }
              ]
            }

            """.ReplaceLineEndings("\n"));
    }
}
