using System.Text;
using System.Text.Json;

namespace DevKit.Cli.Tests;

public sealed class TimeCommandTests
{
    // 2026-12-14T08:00:00.25Z; 1797224400 is 05:00:00Z the same day, three hours earlier.
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 8, 0, 0, 250, TimeSpan.Zero);

    // The local zone is made here rather than looked up, so that its ID is the same on every operating system.
    private static readonly TimeZoneInfo s_localZone =
        TimeZoneInfo.CreateCustomTimeZone("Asia/Kolkata", new TimeSpan(5, 30, 0), "India Standard Time", "India Standard Time");

    private const string NotATime =
        "is not a time: give Unix seconds or milliseconds (such as 1797224400) or an ISO 8601 date and time (such as 2026-12-14T05:00:00Z).";

    private const string UnitOnlyForNumbers = "error: --unit applies only when the value is a Unix timestamp.\n";

    private static Task<CliResult> RunAsync(params string[] args) => RunAsync(stdin: null, args);

    private static Task<CliResult> RunAsync(string? stdin, string[] args, TimeZoneInfo? localZone = null) =>
        CliHarness.RunAsync(
            args, stdin is null ? null : Encoding.UTF8.GetBytes(stdin), timeProvider: new FixedTimeProvider(s_now, localZone ?? s_localZone));

    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));

    [Fact]
    public async Task Without_a_value_prints_the_current_time_in_the_local_zone()
    {
        var result = await RunAsync("time");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe(Lines(
            "UTC:      2026-12-14T08:00:00.25Z",
            "Zone:     2026-12-14T13:30:00.25+05:30 (Asia/Kolkata)",
            "Unix s:   1797235200",
            "Unix ms:  1797235200250",
            "Relative: now"));
    }

    [Fact]
    public async Task Converts_unix_seconds_to_the_chosen_zone()
    {
        var result = await RunAsync("time", "1797224400", "--tz", "America/New_York");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe(Lines(
            "UTC:      2026-12-14T05:00:00Z",
            "Zone:     2026-12-14T00:00:00-05:00 (America/New_York)",
            "Unix s:   1797224400",
            "Unix ms:  1797224400000",
            "Relative: 3 hours ago"));
    }

    [Theory]
    [InlineData("1797224400")]
    [InlineData("1797224400000")]
    [InlineData("2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T10:30:00+05:30")]
    [InlineData("2026-12-14 05:00")]
    [InlineData("2026-12-14T00:00:00-05:00")]
    public async Task Every_form_of_the_same_instant_gives_the_same_output(string value)
    {
        var result = await RunAsync("time", value, "--tz", "UTC");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Lines(
            "UTC:      2026-12-14T05:00:00Z",
            "Zone:     2026-12-14T05:00:00+00:00 (UTC)",
            "Unix s:   1797224400",
            "Unix ms:  1797224400000",
            "Relative: 3 hours ago"));
    }

    [Theory]
    [InlineData("Asia/Kolkata", "2026-12-14T10:30:00+05:30 (Asia/Kolkata)")]
    [InlineData("asia/kolkata", "2026-12-14T10:30:00+05:30 (Asia/Kolkata)")]
    [InlineData("america/detroit", "2026-12-14T00:00:00-05:00 (America/Detroit)")]
    [InlineData("Asia/Calcutta", "2026-12-14T10:30:00+05:30 (Asia/Calcutta)")]
    [InlineData("India Standard Time", "2026-12-14T10:30:00+05:30 (India Standard Time)")]
    [InlineData("Eastern Standard Time", "2026-12-14T00:00:00-05:00 (Eastern Standard Time)")]
    [InlineData("Asia/Kathmandu", "2026-12-14T10:45:00+05:45 (Asia/Kathmandu)")]
    [InlineData("utc", "2026-12-14T05:00:00+00:00 (UTC)")]
    public async Task Accepts_iana_and_windows_zone_ids_on_every_system(string zone, string expected)
    {
        var result = await RunAsync("time", "1797224400", "--tz", zone);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain($"\nZone:     {expected}\n");
    }

    [Theory]
    [InlineData("2026-03-08T06:59:59Z", "2026-03-08T01:59:59-05:00 (America/New_York)")]
    [InlineData("2026-03-08T07:00:00Z", "2026-03-08T03:00:00-04:00 (America/New_York, daylight saving time)")]
    [InlineData("2026-11-01T05:30:00Z", "2026-11-01T01:30:00-04:00 (America/New_York, daylight saving time)")]
    [InlineData("2026-11-01T06:30:00Z", "2026-11-01T01:30:00-05:00 (America/New_York)")]
    public async Task Shows_daylight_saving_time_around_the_new_york_transitions(string value, string expected)
    {
        var result = await RunAsync("time", value, "--tz", "America/New_York");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain($"\nZone:     {expected}\n");
    }

    [Fact]
    public async Task The_default_zone_is_the_clock_s_local_zone()
    {
        var result = await RunAsync(stdin: null, ["time", "1797224400"], TimeZoneInfo.Utc);

        result.Stdout.ShouldContain("\nZone:     2026-12-14T05:00:00+00:00 (UTC)\n");
    }

    [Fact]
    public async Task Json_prints_one_object()
    {
        var result = await RunAsync("time", "2026-07-01T16:00:00.5Z", "--tz", "America/New_York", "--json");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe("""
            {
              "input": "iso8601",
              "utc": "2026-07-01T16:00:00.5Z",
              "zone": {
                "id": "America/New_York",
                "time": "2026-07-01T12:00:00.5-04:00",
                "utcOffset": "-04:00",
                "isDaylightSavingTime": true
              },
              "unixSeconds": 1782921600,
              "unixMilliseconds": 1782921600500,
              "relative": "165 days ago"
            }

            """.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(new string[0], "now", 1_797_235_200_250)]
    [InlineData(new[] { "1797224400" }, "unixSeconds", 1_797_224_400_000)]
    [InlineData(new[] { "1797224400000" }, "unixMilliseconds", 1_797_224_400_000)]
    [InlineData(new[] { "1797224400", "--unit", "ms" }, "unixMilliseconds", 1_797_224_400)]
    [InlineData(new[] { "2026-12-14" }, "iso8601", 1_797_206_400_000)]
    public async Task Json_says_how_the_value_was_read(string[] args, string input, long milliseconds)
    {
        var result = await RunAsync(["time", .. args, "--json"]);

        result.ExitCode.ShouldBe(0);
        using var json = JsonDocument.Parse(result.Stdout);
        json.RootElement.GetProperty("input").GetString().ShouldBe(input);
        json.RootElement.GetProperty("unixMilliseconds").GetInt64().ShouldBe(milliseconds);
        json.RootElement.GetProperty("zone").GetProperty("id").GetString().ShouldBe("Asia/Kolkata");
    }

    [Theory]
    [InlineData("1797224400", "s", "2026-12-14T05:00:00Z")]
    [InlineData("1797224400", "ms", "1970-01-21T19:13:44.4Z")]
    [InlineData("100000000000", "s", "5138-11-16T09:46:40Z")]
    [InlineData("100000000000", "ms", "1973-03-03T09:46:40Z")]
    public async Task Unit_overrides_the_guess_from_the_size(string value, string unit, string utc)
    {
        var result = await RunAsync("time", value, "--unit", unit, "--tz", "UTC");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldStartWith($"UTC:      {utc}\n");
    }

    [Fact]
    public async Task Negative_unix_times_are_values_not_options()
    {
        var result = await RunAsync("time", "-86400", "--tz", "UTC");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldStartWith("UTC:      1969-12-31T00:00:00Z\n");
        result.Stdout.ShouldContain("\nUnix s:   -86400\n");
    }

    [Theory]
    [InlineData("1797224400\n")]
    [InlineData("  1797224400 \r\n")]
    [InlineData("2026-12-14T05:00:00Z")]
    [InlineData("\uFEFF1797224400\n")]
    public async Task A_dash_reads_the_value_from_standard_input(string stdin)
    {
        var result = await RunAsync(stdin, ["time", "-", "--tz", "UTC"]);

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldStartWith("UTC:      2026-12-14T05:00:00Z\n");
    }

    [Fact]
    public async Task Without_a_value_piped_input_is_ignored()
    {
        var result = await RunAsync("1797224400\n", ["time", "--tz", "UTC"]);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldStartWith("UTC:      2026-12-14T08:00:00.25Z\n");
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    public async Task An_empty_value_on_standard_input_exits_with_1(string stdin)
    {
        var result = await RunAsync(stdin, ["time", "-"]);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: The time is empty: give Unix seconds or milliseconds, or an ISO 8601 date and time.\n");
    }

    [Fact]
    public async Task Input_that_is_not_utf8_exits_with_1()
    {
        var result = await CliHarness.RunAsync(["time", "-"], [0x31, 0xFF, 0x32], timeProvider: new FixedTimeProvider(s_now));

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldStartWith("error: the input is not UTF-8 text");
    }

    [Theory]
    [InlineData("abc", $"'abc' {NotATime}")]
    [InlineData("", "The time is empty: give Unix seconds or milliseconds, or an ISO 8601 date and time.")]
    [InlineData("2026-02-29", "'2026-02-29' is not a valid date and time: 2026-02 has no day 29.")]
    [InlineData("2016-12-31T23:59:60Z", "'2016-12-31T23:59:60Z' is not a valid date and time: leap seconds (second 60) are not supported.")]
    [InlineData(
        "1797224400000000",
        "'1797224400000000' is out of range for Unix milliseconds: use -62135596800000 to 253402300799999 (years 0001 to 9999)."
        + " Microsecond and nanosecond timestamps are not supported.")]
    public async Task Invalid_values_exit_with_1(string value, string error)
    {
        var result = await RunAsync("time", value);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"error: {error}\n");
    }

    [Fact]
    public async Task Seconds_too_large_for_the_unit_exit_with_1()
    {
        var result = await RunAsync("time", "1797224400000", "--unit", "s");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: '1797224400000' is out of range for Unix seconds: use -62135596800 to 253402300799 (years 0001 to 9999).\n");
    }

    [Fact]
    public async Task A_time_that_cannot_be_shown_in_the_zone_exits_with_1()
    {
        var result = await RunAsync("time", "9999-12-31T23:00:00Z", "--tz", "Asia/Kolkata");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: 9999-12-31T23:00:00Z cannot be shown in Asia/Kolkata: the local time there would be outside years 0001 to 9999.\n");
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Not A Zone")]
    [InlineData("+05:30")]
    [InlineData("")]
    public async Task An_unknown_zone_is_a_usage_error(string zone)
    {
        var result = await RunAsync("time", "1797224400", "--tz", zone);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"error: '{zone}' is not a time zone this system knows: use an IANA ID such as Europe/London, a Windows ID such as 'GMT Standard Time', or UTC.\n" +
            "Run 'devkit time --help' for usage.\n");
    }

    [Theory]
    [InlineData("sec")]
    [InlineData("S")]
    [InlineData("us")]
    public async Task Units_other_than_s_and_ms_are_usage_errors(string unit)
    {
        var result = await RunAsync("time", "1797224400", "--unit", unit);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith($"error: Argument '{unit}' not recognized. Must be one of:");
        result.Stderr.ShouldEndWith("Run 'devkit time --help' for usage.\n");
    }

    [Theory]
    [InlineData("time", "--unit", "s")]
    [InlineData("time", "2026-12-14T05:00:00Z", "--unit", "ms")]
    [InlineData("time", "2026-12-14", "--unit", "s", "--json")]
    public async Task Unit_without_a_unix_timestamp_is_a_usage_error(params string[] args)
    {
        var result = await RunAsync(args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(UnitOnlyForNumbers);
    }

    [Theory]
    [InlineData("--tz")]
    [InlineData("--unit")]
    public async Task An_option_without_its_value_is_a_usage_error(string option)
    {
        var result = await RunAsync("time", option);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            $"error: Required argument missing for option: '{option}'.\n" +
            "Run 'devkit time --help' for usage.\n");
    }

    [Theory]
    [InlineData("--tz", "UTC")]
    [InlineData("--unit", "s")]
    public async Task An_option_given_twice_is_a_usage_error(string option, string value)
    {
        var result = await RunAsync("time", "1797224400", option, value, option, value);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith($"error: Option '{option}' expects a single argument but 2 were provided.");
    }

    [Fact]
    public async Task A_second_value_is_a_usage_error()
    {
        var result = await RunAsync("time", "1797224400", "1797224401");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: Unrecognized command or argument '1797224401'.");
    }

    [Fact]
    public async Task Cancelling_while_reading_standard_input_returns_130()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await CliHarness.RunAsync(["time", "-"], Encoding.UTF8.GetBytes("1797224400"), cancelled.Token, new FixedTimeProvider(s_now));

        result.ExitCode.ShouldBe(130);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: cancelled\n");
    }

    [Fact]
    public async Task Without_a_fixed_clock_shows_the_system_time()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var result = await CliHarness.RunAsync("time", "--json", "--tz", "UTC");
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        result.ExitCode.ShouldBe(0);
        using var json = JsonDocument.Parse(result.Stdout);
        json.RootElement.GetProperty("unixMilliseconds").GetInt64().ShouldBeInRange(before, after);
        json.RootElement.GetProperty("relative").GetString().ShouldBe("now");
    }

    [Fact]
    public async Task Output_is_utf8_with_lf_line_endings_and_no_byte_order_mark()
    {
        var result = await RunAsync("time", "0", "--tz", "UTC");

        result.StdoutBytes[0].ShouldBe((byte)'U');
        result.Stdout.ShouldNotContain('\r');
        result.Stdout.ShouldEndWith("\nRelative: 56 years ago\n");
    }
}
