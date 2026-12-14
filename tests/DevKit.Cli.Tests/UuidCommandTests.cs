using System.Globalization;
using System.Text.RegularExpressions;

namespace DevKit.Cli.Tests;

public sealed class UuidCommandTests
{
    [Fact]
    public async Task Prints_one_lowercase_hyphenated_version_4_uuid_by_default()
    {
        var result = await CliHarness.RunAsync("uuid");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldMatch("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\n$");
    }

    [Fact]
    public async Task Version_7_prints_ascending_uuids_that_start_with_the_current_time()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var result = await CliHarness.RunAsync("uuid", "--version", "7", "--count", "500");
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        var lines = Lines(result);
        lines.Count.ShouldBe(500);
        lines.ShouldAllBe(line => Regex.IsMatch(line, "^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"));
        for (var i = 1; i < lines.Count; i++)
        {
            string.CompareOrdinal(lines[i - 1], lines[i]).ShouldBeLessThan(0, $"line {i} does not sort after line {i - 1}");
        }

        var timestamps = lines.Select(TimestampOf).ToList();
        timestamps.ShouldBe(timestamps.Order());
        timestamps[0].ShouldBeGreaterThanOrEqualTo(before);
        timestamps[^1].ShouldBeLessThanOrEqualTo(after);
    }

    [Fact]
    public async Task Version_7_takes_its_timestamp_from_the_console_clock()
    {
        var now = new DateTimeOffset(2026, 12, 14, 5, 0, 0, 123, TimeSpan.Zero);

        var result = await CliHarness.RunAsync(
            ["uuid", "--version", "7", "--count", "3"], stdin: null, timeProvider: new FixedTimeProvider(now));

        result.ExitCode.ShouldBe(0);
        Lines(result).ShouldAllBe(line => TimestampOf(line) == now.ToUnixTimeMilliseconds());
    }

    [Theory]
    [InlineData(new string[0], '4', false, true)]
    [InlineData(new[] { "--upper" }, '4', true, true)]
    [InlineData(new[] { "--no-hyphens" }, '4', false, false)]
    [InlineData(new[] { "--upper", "--no-hyphens" }, '4', true, false)]
    [InlineData(new[] { "--version", "4", "--no-hyphens", "--upper" }, '4', true, false)]
    [InlineData(new[] { "-v", "7" }, '7', false, true)]
    [InlineData(new[] { "-v", "7", "--upper" }, '7', true, true)]
    [InlineData(new[] { "--no-hyphens", "-v", "7" }, '7', false, false)]
    [InlineData(new[] { "--upper", "--version", "7", "--no-hyphens" }, '7', true, false)]
    public async Task Options_combine_in_any_order(string[] options, char version, bool upper, bool hyphens)
    {
        var result = await CliHarness.RunAsync(["uuid", .. options, "-n", "20"], stdin: null);

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        var hex = upper ? "[0-9A-F]" : "[0-9a-f]";
        var variant = upper ? "[89AB]" : "[89ab]";
        var separator = hyphens ? "-" : string.Empty;
        var pattern = $"^{hex}{{8}}{separator}{hex}{{4}}{separator}{version}{hex}{{3}}{separator}{variant}{hex}{{3}}{separator}{hex}{{12}}$";
        var lines = Lines(result);
        lines.Count.ShouldBe(20);
        lines.ShouldAllBe(line => Regex.IsMatch(line, pattern));
        lines.Distinct().Count().ShouldBe(20);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("7")]
    public async Task Count_accepts_the_maximum_of_10000(string version)
    {
        var result = await CliHarness.RunAsync("uuid", "-v", version, "--count", "10000");

        result.ExitCode.ShouldBe(0);
        var lines = Lines(result);
        lines.Count.ShouldBe(10_000);
        lines.Distinct().Count().ShouldBe(10_000);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10001")]
    [InlineData("2147483648")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Count_outside_1_to_10000_is_a_usage_error(string count)
    {
        var result = await CliHarness.RunAsync("uuid", "--count", count);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"error: '{count}' is not a valid count: use a whole number from 1 to 10000.\n" +
            "Run 'devkit uuid --help' for usage.\n");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("5")]
    [InlineData("8")]
    [InlineData("v7")]
    [InlineData("07")]
    public async Task Versions_other_than_4_and_7_are_usage_errors(string version)
    {
        var result = await CliHarness.RunAsync("uuid", "--version", version);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith($"error: Argument '{version}' not recognized. Must be one of:");
        result.Stderr.ShouldEndWith("Run 'devkit uuid --help' for usage.\n");
    }

    [Theory]
    [InlineData("--count")]
    [InlineData("-n")]
    [InlineData("--version")]
    [InlineData("-v")]
    public async Task An_option_without_its_value_is_a_usage_error(string option)
    {
        var result = await CliHarness.RunAsync("uuid", option);

        // Exactly one error: the --count parser must not add a second one about an empty count.
        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"error: Required argument missing for option: '{option}'.\n" +
            "Run 'devkit uuid --help' for usage.\n");
    }

    [Theory]
    [InlineData("--count")]
    [InlineData("--version")]
    public async Task An_option_given_twice_is_a_usage_error(string option)
    {
        var value = option == "--count" ? "3" : "7";

        var result = await CliHarness.RunAsync("uuid", option, value, option, value);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith($"error: Option '{option}' expects a single argument but 2 were provided.");
    }

    [Fact]
    public async Task Positional_arguments_are_rejected()
    {
        var result = await CliHarness.RunAsync("uuid", "5");

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith("error: Unrecognized command or argument '5'.");
    }

    [Fact]
    public async Task Standard_input_is_ignored()
    {
        var result = await CliHarness.RunWithInputAsync("not a uuid\n", "uuid", "-n", "2");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        Lines(result).Count.ShouldBe(2);
        result.Stdout.ShouldNotContain("not a uuid");
    }

    [Fact]
    public async Task Cancelling_returns_exit_code_130_and_prints_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await CliHarness.RunAsync(["uuid", "-n", "10000"], stdin: null, cancelled.Token);

        result.ExitCode.ShouldBe(130);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: cancelled\n");
    }

    [Fact]
    public async Task The_tool_version_option_still_works_next_to_the_uuid_version_option()
    {
        var result = await CliHarness.RunAsync("--version");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldMatch(@"^\d+\.\d+\.\d+");
    }

    private static List<string> Lines(CliResult result)
    {
        result.Stdout.ShouldEndWith("\n");
        result.Stdout.ShouldNotContain('\r');
        return [.. result.Stdout[..^1].Split('\n')];
    }

    /// <summary>Reads the 48-bit Unix timestamp in milliseconds from the first 12 hex digits of a version 7 UUID.</summary>
    private static long TimestampOf(string uuid) =>
        long.Parse(uuid[..8] + uuid[9..13], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
