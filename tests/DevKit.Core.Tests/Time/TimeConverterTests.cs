using DevKit.Core.Time;

namespace DevKit.Core.Tests.Time;

public sealed class TimeConverterTests
{
    private const string NotATime =
        "is not a time: give Unix seconds or milliseconds (such as 1797224400) or an ISO 8601 date and time (such as 2026-12-14T05:00:00Z).";

    // 2026-12-14T08:00:00Z, three hours after 1797224400.
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    private static readonly FixedTimeProvider s_clock = new(s_now);

    private static NamedTimeZone Zone(string id)
    {
        TimeZoneLookup.TryFind(id, out var zone).ShouldBeTrue($"{id} is not a known time zone");
        return zone!;
    }

    private static string Iso(TimeInput input) => TimeConverter.FormatUtc(input.Utc);

    [Theory]
    [InlineData("0", "1970-01-01T00:00:00Z")]
    [InlineData("1797224400", "2026-12-14T05:00:00Z")]
    [InlineData("+1797224400", "2026-12-14T05:00:00Z")]
    [InlineData("001797224400", "2026-12-14T05:00:00Z")]
    [InlineData("  1797224400\n", "2026-12-14T05:00:00Z")]
    [InlineData("1797224400.5", "2026-12-14T05:00:00.5Z")]
    [InlineData("1797224400.123456789", "2026-12-14T05:00:00.1234567Z")]
    [InlineData("-86400", "1969-12-31T00:00:00Z")]
    [InlineData("-0.5", "1969-12-31T23:59:59.5Z")]
    [InlineData("99999999999", "5138-11-16T09:46:39Z")]
    [InlineData("-62135596800", "0001-01-01T00:00:00Z")]
    public void Reads_numbers_below_the_threshold_as_unix_seconds(string value, string expected)
    {
        var input = TimeConverter.Parse(value);

        input.Kind.ShouldBe(TimeInputKind.UnixSeconds);
        Iso(input).ShouldBe(expected);
        input.Utc.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData("100000000000", "1973-03-03T09:46:40Z")]
    [InlineData("1797224400000", "2026-12-14T05:00:00Z")]
    [InlineData("1797224400123", "2026-12-14T05:00:00.123Z")]
    [InlineData("1797224400123.4", "2026-12-14T05:00:00.1234Z")]
    [InlineData("-100000000000", "1966-10-31T14:13:20Z")]
    [InlineData("253402300799999", "9999-12-31T23:59:59.999Z")]
    [InlineData("-62135596800000", "0001-01-01T00:00:00Z")]
    public void Reads_numbers_from_the_threshold_up_as_unix_milliseconds(string value, string expected)
    {
        var input = TimeConverter.Parse(value);

        input.Kind.ShouldBe(TimeInputKind.UnixMilliseconds);
        Iso(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData("1797224400", UnixTimeUnit.Milliseconds, TimeInputKind.UnixMilliseconds, "1970-01-21T19:13:44.4Z")]
    [InlineData("12", UnixTimeUnit.Milliseconds, TimeInputKind.UnixMilliseconds, "1970-01-01T00:00:00.012Z")]
    [InlineData("100000000000", UnixTimeUnit.Seconds, TimeInputKind.UnixSeconds, "5138-11-16T09:46:40Z")]
    [InlineData("253402300799", UnixTimeUnit.Seconds, TimeInputKind.UnixSeconds, "9999-12-31T23:59:59Z")]
    [InlineData("1797224400", UnixTimeUnit.Seconds, TimeInputKind.UnixSeconds, "2026-12-14T05:00:00Z")]
    public void An_explicit_unit_overrides_the_guess(string value, UnixTimeUnit unit, TimeInputKind kind, string expected)
    {
        var input = TimeConverter.Parse(value, unit);

        input.Kind.ShouldBe(kind);
        Iso(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData("253402300800", UnixTimeUnit.Seconds)]
    [InlineData("-62135596801", UnixTimeUnit.Seconds)]
    [InlineData("1797224400000", UnixTimeUnit.Seconds)]
    [InlineData("99999999999999999999999999999999999", UnixTimeUnit.Seconds)]
    public void Seconds_outside_years_1_to_9999_are_rejected(string value, UnixTimeUnit? unit)
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse(value, unit)).Message.ShouldBe(
            $"'{value}' is out of range for Unix seconds: use -62135596800 to 253402300799 (years 0001 to 9999).");
    }

    [Theory]
    [InlineData("253402300800000")]
    [InlineData("-62135596800001")]
    [InlineData("1797224400000000")]
    [InlineData("1797224400000000000")]
    [InlineData("99999999999999999999999999999999999")]
    public void Guessed_milliseconds_out_of_range_mention_microseconds(string value)
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse(value)).Message.ShouldBe(
            $"'{value}' is out of range for Unix milliseconds: use -62135596800000 to 253402300799999 (years 0001 to 9999)." +
            " Microsecond and nanosecond timestamps are not supported.");
    }

    [Fact]
    public void Explicit_milliseconds_out_of_range_do_not_mention_microseconds()
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse("253402300800000", UnixTimeUnit.Milliseconds)).Message.ShouldBe(
            "'253402300800000' is out of range for Unix milliseconds: use -62135596800000 to 253402300799999 (years 0001 to 9999).");
    }

    [Theory]
    [InlineData("2026-12-14T05:00:00Z", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14t05:00:00z", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14 05:00:00Z", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T05:00Z", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T10:30:00+05:30", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T10:30:00+0530", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T10:00+05", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T00:00:00-05:00", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T05:00:00-00:00", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-15T00:30:00+14:00", "2026-12-14T10:30:00Z")]
    [InlineData("2026-12-13T16:00:00-14:00", "2026-12-14T06:00:00Z")]
    [InlineData("2026-12-14T05:00:00.5Z", "2026-12-14T05:00:00.5Z")]
    [InlineData("2026-12-14T05:00:00,25Z", "2026-12-14T05:00:00.25Z")]
    [InlineData("2026-12-14T05:00:00.000Z", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T05:00:00.123456789Z", "2026-12-14T05:00:00.1234567Z")]
    [InlineData("2024-02-29T00:00:00Z", "2024-02-29T00:00:00Z")]
    [InlineData("0001-01-01T00:00:00Z", "0001-01-01T00:00:00Z")]
    [InlineData("0001-01-01T05:00:00+05:00", "0001-01-01T00:00:00Z")]
    [InlineData("9999-12-31T23:59:59.9999999Z", "9999-12-31T23:59:59.9999999Z")]
    [InlineData("  2026-12-14T05:00:00Z \r\n", "2026-12-14T05:00:00Z")]
    public void Reads_iso_8601_dates_and_times_with_offsets(string value, string expected)
    {
        var input = TimeConverter.Parse(value);

        input.Kind.ShouldBe(TimeInputKind.Iso8601);
        Iso(input).ShouldBe(expected);
        input.Utc.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData("2026-12-14T05:00:00", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14T05:00", "2026-12-14T05:00:00Z")]
    [InlineData("2026-12-14 05:00:00.75", "2026-12-14T05:00:00.75Z")]
    [InlineData("2026-12-14", "2026-12-14T00:00:00Z")]
    public void Reads_a_time_without_an_offset_as_utc(string value, string expected)
    {
        Iso(TimeConverter.Parse(value)).ShouldBe(expected);
    }

    [Fact]
    public void A_unit_does_not_apply_to_iso_8601()
    {
        TimeConverter.Parse("2026-12-14T05:00:00Z", UnixTimeUnit.Milliseconds).ShouldBe(
            new TimeInput(new DateTimeOffset(2026, 12, 14, 5, 0, 0, TimeSpan.Zero), TimeInputKind.Iso8601));
    }

    [Theory]
    [InlineData("0000-01-01", "years run from 0001 to 9999")]
    [InlineData("2026-13-01", "there is no month 13")]
    [InlineData("2026-00-10", "there is no month 00")]
    [InlineData("2026-12-00", "2026-12 has no day 00")]
    [InlineData("2026-02-29", "2026-02 has no day 29")]
    [InlineData("2026-04-31T00:00Z", "2026-04 has no day 31")]
    [InlineData("2026-12-14T24:00:00Z", "the hour must be 00 to 23")]
    [InlineData("2026-12-14T05:60Z", "the minute must be 00 to 59")]
    [InlineData("2016-12-31T23:59:60Z", "leap seconds (second 60) are not supported")]
    [InlineData("2026-12-14T05:00:61Z", "the second must be 00 to 59")]
    [InlineData("2026-12-14T05:00:00+05:60", "the minutes of the offset must be 00 to 59")]
    [InlineData("2026-12-14T05:00:00+14:01", "the offset must be from -14:00 to +14:00")]
    [InlineData("2026-12-14T05:00:00-15", "the offset must be from -14:00 to +14:00")]
    [InlineData("0001-01-01T00:00:00+00:01", "it is outside years 0001 to 9999 in UTC")]
    [InlineData("9999-12-31T23:59:59-00:01", "it is outside years 0001 to 9999 in UTC")]
    public void Rejects_impossible_dates_and_times(string value, string problem)
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse(value)).Message.ShouldBe(
            $"'{value}' is not a valid date and time: {problem}.");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("now")]
    [InlineData("2026/12/14")]
    [InlineData("14-12-2026")]
    [InlineData("20261214T050000Z")]
    [InlineData("2026-12-14T5:00Z")]
    [InlineData("2026-12-14T05Z")]
    [InlineData("2026-12-14Z")]
    [InlineData("2026-12-14T05:00:00.Z")]
    [InlineData("2026-12-14T05:00:00 Z")]
    [InlineData("2026-12-14  05:00Z")]
    [InlineData("2026-12-14T05:00:00+5:30")]
    [InlineData("1.5e9")]
    [InlineData("0x10")]
    [InlineData("1,000")]
    [InlineData(".5")]
    [InlineData("5.")]
    [InlineData("--5")]
    [InlineData("1797224400 1797224400")]
    [InlineData("١٢٣")]
    [InlineData("１２３")]
    public void Rejects_values_that_are_not_times(string value)
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse(value)).Message.ShouldBe($"'{value}' {NotATime}");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    public void Rejects_an_empty_value(string value)
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse(value)).Message.ShouldBe(
            "The time is empty: give Unix seconds or milliseconds, or an ISO 8601 date and time.");
    }

    [Fact]
    public void Error_messages_escape_control_characters_and_shorten_long_values()
    {
        Should.Throw<FormatException>(() => TimeConverter.Parse("bad\u001b[31m\"x\"")).Message
            .ShouldBe($"'bad\\u001B[31m\\\"x\\\"' {NotATime}");

        var message = Should.Throw<FormatException>(() => TimeConverter.Parse(new string('x', 100))).Message;
        message.ShouldBe($"'{new string('x', 64)}...' {NotATime}");

        // A surrogate pair at the cut is not split in half.
        var emoji = new string('x', 63) + "\U0001F600" + "tail";
        Should.Throw<FormatException>(() => TimeConverter.Parse(emoji)).Message.ShouldBe($"'{new string('x', 63)}...' {NotATime}");
    }

    [Fact]
    public void Converts_to_utc_unix_values_and_relative_time()
    {
        var conversion = TimeConverter.Convert("1797224400", Zone("UTC"), s_clock);

        conversion.ShouldBe(new TimeConversion(
            TimeInputKind.UnixSeconds,
            new DateTimeOffset(2026, 12, 14, 5, 0, 0, TimeSpan.Zero),
            "UTC",
            new DateTimeOffset(2026, 12, 14, 5, 0, 0, TimeSpan.Zero),
            IsDaylightSavingTime: false,
            "3 hours ago"));
        conversion.UtcIso8601.ShouldBe("2026-12-14T05:00:00Z");
        conversion.ZoneIso8601.ShouldBe("2026-12-14T05:00:00+00:00");
        conversion.UtcOffset.ShouldBe("+00:00");
        conversion.UnixSeconds.ShouldBe(1_797_224_400);
        conversion.UnixMilliseconds.ShouldBe(1_797_224_400_000);
    }

    [Theory]
    [InlineData("Asia/Kolkata", "2026-12-14T10:30:00+05:30", "+05:30")]
    [InlineData("India Standard Time", "2026-12-14T10:30:00+05:30", "+05:30")]
    [InlineData("America/New_York", "2026-12-14T00:00:00-05:00", "-05:00")]
    [InlineData("Eastern Standard Time", "2026-12-14T00:00:00-05:00", "-05:00")]
    [InlineData("Asia/Kathmandu", "2026-12-14T10:45:00+05:45", "+05:45")]
    [InlineData("Etc/GMT+12", "2026-12-13T17:00:00-12:00", "-12:00")]
    public void Shows_the_time_in_the_chosen_zone(string zoneId, string expected, string offset)
    {
        var conversion = TimeConverter.Convert("2026-12-14T05:00:00Z", Zone(zoneId), s_clock);

        conversion.ZoneId.ShouldBe(zoneId);
        conversion.ZoneIso8601.ShouldBe(expected);
        conversion.UtcOffset.ShouldBe(offset);
        conversion.IsDaylightSavingTime.ShouldBeFalse();
        conversion.UtcIso8601.ShouldBe("2026-12-14T05:00:00Z");
    }

    // America/New_York in 2026: clocks go forward from 02:00 EST to 03:00 EDT on 8 March (07:00Z) and back from
    // 02:00 EDT to 01:00 EST on 1 November (06:00Z), so 01:30 happens twice that night.
    [Theory]
    [InlineData("2026-03-08T06:59:59Z", "2026-03-08T01:59:59-05:00", false)]
    [InlineData("2026-03-08T07:00:00Z", "2026-03-08T03:00:00-04:00", true)]
    [InlineData("2026-07-01T16:00:00Z", "2026-07-01T12:00:00-04:00", true)]
    [InlineData("2026-11-01T05:30:00Z", "2026-11-01T01:30:00-04:00", true)]
    [InlineData("2026-11-01T05:59:59.9999999Z", "2026-11-01T01:59:59.9999999-04:00", true)]
    [InlineData("2026-11-01T06:00:00Z", "2026-11-01T01:00:00-05:00", false)]
    [InlineData("2026-11-01T06:30:00Z", "2026-11-01T01:30:00-05:00", false)]
    public void Follows_daylight_saving_time_across_the_new_york_transitions(string utc, string expected, bool isDst)
    {
        foreach (var zoneId in new[] { "America/New_York", "Eastern Standard Time" })
        {
            var conversion = TimeConverter.Convert(utc, Zone(zoneId), s_clock);

            conversion.ZoneIso8601.ShouldBe(expected, zoneId);
            conversion.IsDaylightSavingTime.ShouldBe(isDst, zoneId);
        }
    }

    [Theory]
    [InlineData("2026-03-08T02:30:00-05:00", "2026-03-08T03:30:00-04:00")]
    [InlineData("2026-11-01T01:30:00-04:00", "2026-11-01T01:30:00-04:00")]
    [InlineData("2026-11-01T01:30:00-05:00", "2026-11-01T01:30:00-05:00")]
    public void An_explicit_offset_picks_the_instant_in_a_gap_or_overlap(string value, string expected)
    {
        TimeConverter.Convert(value, Zone("America/New_York"), s_clock).ZoneIso8601.ShouldBe(expected);
    }

    [Theory]
    [InlineData("1797224400", "3 hours ago")]
    [InlineData("2026-12-14T08:00:00Z", "now")]
    [InlineData("2026-12-14T08:00:00.9Z", "now")]
    [InlineData("2026-12-14T08:00:01Z", "in 1 second")]
    [InlineData("2026-12-16T08:00:00Z", "in 2 days")]
    [InlineData("2026-12-14T13:30:00+05:30", "now")]
    [InlineData("0", "56 years ago")]
    public void Describes_the_time_relative_to_the_clock(string value, string expected)
    {
        TimeConverter.Convert(value, Zone("UTC"), s_clock).Relative.ShouldBe(expected);
    }

    [Fact]
    public void Without_a_value_shows_the_clock_time_and_reads_the_clock_once()
    {
        var clock = new CountingTimeProvider(new DateTimeOffset(2026, 12, 14, 10, 30, 0, 250, new TimeSpan(5, 30, 0)));

        var conversion = TimeConverter.Convert(null, Zone("Asia/Kolkata"), clock);

        clock.Reads.ShouldBe(1);
        conversion.InputKind.ShouldBe(TimeInputKind.Now);
        conversion.UtcIso8601.ShouldBe("2026-12-14T05:00:00.25Z");
        conversion.Utc.Offset.ShouldBe(TimeSpan.Zero);
        conversion.ZoneIso8601.ShouldBe("2026-12-14T10:30:00.25+05:30");
        conversion.UnixSeconds.ShouldBe(1_797_224_400);
        conversion.UnixMilliseconds.ShouldBe(1_797_224_400_250);
        conversion.Relative.ShouldBe("now");
    }

    [Theory]
    [InlineData("-0.5", -1, -500)]
    [InlineData("-0.0001", -1, -1)]
    [InlineData("1797224400.9999", 1_797_224_400, 1_797_224_400_999)]
    public void Unix_values_are_rounded_down(string value, long seconds, long milliseconds)
    {
        var conversion = TimeConverter.Convert(value, Zone("UTC"), s_clock);

        conversion.UnixSeconds.ShouldBe(seconds);
        conversion.UnixMilliseconds.ShouldBe(milliseconds);
    }

    [Theory]
    [InlineData("9999-12-31T23:00:00Z", "Asia/Kolkata")]
    [InlineData("0001-01-01T01:00:00Z", "America/New_York")]
    public void Rejects_a_time_whose_local_time_is_outside_years_1_to_9999(string value, string zoneId)
    {
        Should.Throw<FormatException>(() => TimeConverter.Convert(value, Zone(zoneId), s_clock)).Message.ShouldBe(
            $"{value} cannot be shown in {zoneId}: the local time there would be outside years 0001 to 9999.");
    }

    [Fact]
    public void Shows_the_ends_of_the_range_in_utc()
    {
        TimeConverter.Convert("9999-12-31T23:59:59.9999999Z", Zone("UTC"), s_clock).ZoneIso8601
            .ShouldBe("9999-12-31T23:59:59.9999999+00:00");
        TimeConverter.Convert("-62135596800", Zone("UTC"), s_clock).ZoneIso8601.ShouldBe("0001-01-01T00:00:00+00:00");
    }

    [Fact]
    public void Rejects_null_arguments()
    {
        var utc = Zone("UTC");
        Should.Throw<ArgumentNullException>(() => TimeConverter.Parse(null!));
        Should.Throw<ArgumentNullException>(() => TimeConverter.Convert("0", null!, s_clock));
        Should.Throw<ArgumentNullException>(() => TimeConverter.Convert("0", utc, null!));
        Should.Throw<ArgumentNullException>(() => TimeConverter.Convert(null!, utc, s_now));
        Should.Throw<ArgumentNullException>(() => TimeConverter.Convert(new TimeInput(s_now, TimeInputKind.Now), null!, s_now));
    }

    private sealed class CountingTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public int Reads { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Reads++;
            return now;
        }
    }
}
