using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevKit.Core.Time;

/// <summary>How a time value was given to <see cref="TimeConverter"/>.</summary>
public enum TimeInputKind
{
    /// <summary>No value: the current time.</summary>
    Now,

    /// <summary>A number of seconds since 1970-01-01T00:00:00Z.</summary>
    UnixSeconds,

    /// <summary>A number of milliseconds since 1970-01-01T00:00:00Z.</summary>
    UnixMilliseconds,

    /// <summary>An ISO 8601 (RFC 3339) date, or date and time.</summary>
    Iso8601,
}

/// <summary>The unit of a Unix timestamp.</summary>
public enum UnixTimeUnit
{
    /// <summary>Seconds since 1970-01-01T00:00:00Z.</summary>
    Seconds,

    /// <summary>Milliseconds since 1970-01-01T00:00:00Z.</summary>
    Milliseconds,
}

/// <summary>A point in time and how it was given.</summary>
/// <param name="Utc">The instant, with a zero offset.</param>
/// <param name="Kind">How the value was written.</param>
public sealed record TimeInput(DateTimeOffset Utc, TimeInputKind Kind);

/// <summary>One instant in UTC, in a time zone, as Unix timestamps and relative to the current time.</summary>
/// <param name="InputKind">How the value was given.</param>
/// <param name="Utc">The instant, with a zero offset.</param>
/// <param name="ZoneId">The ID of the time zone the instant is shown in.</param>
/// <param name="ZoneTime">The instant as the local time and offset in that zone.</param>
/// <param name="IsDaylightSavingTime">Whether daylight saving time is in effect in the zone at that instant.</param>
/// <param name="Relative">The instant relative to now, such as <c>3 hours ago</c>, <c>in 2 days</c> or <c>now</c>.</param>
public sealed record TimeConversion(
    TimeInputKind InputKind,
    DateTimeOffset Utc,
    string ZoneId,
    DateTimeOffset ZoneTime,
    bool IsDaylightSavingTime,
    string Relative)
{
    /// <summary>Gets the whole seconds since 1970-01-01T00:00:00Z, rounded down.</summary>
    public long UnixSeconds => Utc.ToUnixTimeSeconds();

    /// <summary>Gets the whole milliseconds since 1970-01-01T00:00:00Z, rounded down.</summary>
    public long UnixMilliseconds => Utc.ToUnixTimeMilliseconds();

    /// <summary>Gets <see cref="Utc"/> in ISO 8601 form, such as <c>2026-12-14T05:00:00Z</c>; fractions of a second only when there are any.</summary>
    public string UtcIso8601 => TimeConverter.FormatUtc(Utc);

    /// <summary>Gets <see cref="ZoneTime"/> in ISO 8601 form with its offset, such as <c>2026-12-14T10:30:00+05:30</c>.</summary>
    public string ZoneIso8601 => ZoneTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);

    /// <summary>Gets the zone's offset from UTC at that instant, such as <c>+05:30</c> or <c>-04:00</c>.</summary>
    public string UtcOffset => ZoneTime.ToString("zzz", CultureInfo.InvariantCulture);
}

/// <summary>
/// Reads a time given as Unix seconds, Unix milliseconds or an ISO 8601 date and time, and shows it in UTC, in a time
/// zone, as Unix timestamps and relative to now.
/// </summary>
public static partial class TimeConverter
{
    /// <summary>
    /// The smallest magnitude that is read as milliseconds rather than seconds when no unit is given:
    /// 100,000,000,000. As seconds that is in the year 5138; as milliseconds it is 1973-03-03T09:46:40Z, so current
    /// times in either unit are told apart, and only milliseconds before March 1973 need an explicit unit.
    /// </summary>
    public const long MillisecondsThreshold = 100_000_000_000;

    // Longer values are cut short in error messages, which may quote a whole piped file.
    private const int MaxQuotedLength = 64;

    // Beyond any supported time in either unit, and small enough that converting it to ticks cannot overflow a decimal.
    private const decimal MaxAbsoluteTimestamp = 1_000_000_000_000_000m;

    private static readonly long s_minUnixSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long s_maxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    /// <summary>
    /// Reads <paramref name="value"/> (see <see cref="Parse"/>), or takes the current time when it is
    /// <see langword="null"/>, and shows it in <paramref name="zone"/> and relative to now.
    /// </summary>
    /// <param name="value">The time, or <see langword="null"/> for now.</param>
    /// <param name="zone">The time zone to show the time in.</param>
    /// <param name="timeProvider">The clock for now; it is read once.</param>
    /// <param name="unit">The unit of a Unix timestamp; <see langword="null"/> tells seconds and milliseconds apart by size.</param>
    /// <exception cref="FormatException">
    /// The value is not a valid time, is outside years 0001 to 9999, or cannot be shown in the zone because its local
    /// time there would be.
    /// </exception>
    public static TimeConversion Convert(string? value, NamedTimeZone zone, TimeProvider timeProvider, UnixTimeUnit? unit = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var now = timeProvider.GetUtcNow().ToUniversalTime();
        var input = value is null ? new TimeInput(now, TimeInputKind.Now) : Parse(value, unit);
        return Convert(input, zone, now);
    }

    /// <summary>Shows <paramref name="input"/> in <paramref name="zone"/> and relative to <paramref name="now"/>.</summary>
    /// <exception cref="FormatException">The local time in the zone would be outside years 0001 to 9999.</exception>
    public static TimeConversion Convert(TimeInput input, NamedTimeZone zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(zone);

        var utc = input.Utc.ToUniversalTime();
        var offset = zone.Zone.GetUtcOffset(utc);
        var localTicks = utc.UtcTicks + offset.Ticks;
        if (localTicks < DateTime.MinValue.Ticks || localTicks > DateTime.MaxValue.Ticks)
        {
            throw new FormatException(
                $"{FormatUtc(utc)} cannot be shown in {zone.Id}: the local time there would be outside years 0001 to 9999.");
        }

        return new TimeConversion(
            input.Kind,
            utc,
            zone.Id,
            new DateTimeOffset(localTicks, offset),
            zone.Zone.IsDaylightSavingTime(utc),
            RelativeTime.Describe(utc, now));
    }

    /// <summary>
    /// Reads a time given as a Unix timestamp or an ISO 8601 date and time. Surrounding whitespace is ignored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A number, optionally signed and with a decimal fraction, is a Unix timestamp. Without a
    /// <paramref name="unit"/>, a magnitude below <see cref="MillisecondsThreshold"/> is seconds and anything larger
    /// is milliseconds.
    /// </para>
    /// <para>
    /// Anything else must be an ISO 8601 date (<c>2026-12-14</c>, read as midnight) or date and time in the extended
    /// format that RFC 3339 uses: <c>2026-12-14T05:00Z</c>, <c>2026-12-14T10:30:00.5+05:30</c>. The <c>T</c> may be
    /// a space, letters may be lowercase, the seconds and fraction are optional (digits after the seventh are
    /// dropped), and an offset may be <c>Z</c>, <c>±hh:mm</c>, <c>±hhmm</c> or <c>±hh</c>. A time without an offset
    /// is read as UTC. Leap seconds (<c>:60</c>) are not supported.
    /// </para>
    /// </remarks>
    /// <param name="value">The time.</param>
    /// <param name="unit">
    /// The unit of a Unix timestamp; <see langword="null"/> tells seconds and milliseconds apart by size. It does not
    /// apply to an ISO 8601 value.
    /// </param>
    /// <exception cref="FormatException">The value is not a valid time, or is outside years 0001 to 9999 in UTC.</exception>
    public static TimeInput Parse(string value, UnixTimeUnit? unit = null)
    {
        ArgumentNullException.ThrowIfNull(value);

        var text = value.Trim();
        if (text.Length == 0)
        {
            throw new FormatException("The time is empty: give Unix seconds or milliseconds, or an ISO 8601 date and time.");
        }

        if (UnixTimestampPattern().IsMatch(text))
        {
            return ParseUnixTimestamp(text, unit);
        }

        var match = Iso8601Pattern().Match(text);
        if (match.Success)
        {
            return ParseIso8601(text, match);
        }

        throw new FormatException(
            $"{Quote(text)} is not a time: give Unix seconds or milliseconds (such as 1797224400) or an ISO 8601 date and time (such as 2026-12-14T05:00:00Z).");
    }

    /// <summary>Formats an instant in ISO 8601 UTC form, with a fraction of a second only when it has one.</summary>
    internal static string FormatUtc(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    private static TimeInput ParseUnixTimestamp(string text, UnixTimeUnit? unit)
    {
        var isNumber = decimal.TryParse(
            text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number);
        var magnitude = isNumber ? Math.Abs(number) : decimal.MaxValue;
        var resolved = unit ?? (magnitude < MillisecondsThreshold ? UnixTimeUnit.Seconds : UnixTimeUnit.Milliseconds);
        if (magnitude < MaxAbsoluteTimestamp)
        {
            var ticksPerUnit = resolved == UnixTimeUnit.Seconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMillisecond;
            var ticks = DateTime.UnixEpoch.Ticks + decimal.Floor(number * ticksPerUnit);
            if (ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
            {
                var kind = resolved == UnixTimeUnit.Seconds ? TimeInputKind.UnixSeconds : TimeInputKind.UnixMilliseconds;
                return new TimeInput(new DateTimeOffset((long)ticks, TimeSpan.Zero), kind);
            }
        }

        throw new FormatException(resolved == UnixTimeUnit.Seconds
            ? $"{Quote(text)} is out of range for Unix seconds: use {s_minUnixSeconds} to {s_maxUnixSeconds} (years 0001 to 9999)."
            : $"{Quote(text)} is out of range for Unix milliseconds: use {s_minUnixSeconds * 1000} to {(s_maxUnixSeconds * 1000) + 999} (years 0001 to 9999)."
              + (unit is null ? " Microsecond and nanosecond timestamps are not supported." : string.Empty));
    }

    private static TimeInput ParseIso8601(string text, Match match)
    {
        var year = Number(match, "year");
        var month = Number(match, "month");
        var day = Number(match, "day");
        var hour = Number(match, "hour");
        var minute = Number(match, "minute");
        var second = Number(match, "second");
        var offsetHours = Number(match, "offsetHours");
        var offsetMinutes = Number(match, "offsetMinutes");

        var problem = year == 0 ? "years run from 0001 to 9999"
            : month is < 1 or > 12 ? $"there is no month {month:00}"
            : day < 1 || day > DateTime.DaysInMonth(year, month) ? $"{year:0000}-{month:00} has no day {day:00}"
            : hour > 23 ? "the hour must be 00 to 23"
            : minute > 59 ? "the minute must be 00 to 59"
            : second == 60 ? "leap seconds (second 60) are not supported"
            : second > 60 ? "the second must be 00 to 59"
            : offsetMinutes > 59 ? "the minutes of the offset must be 00 to 59"
            : (offsetHours * 60) + offsetMinutes > 14 * 60 ? "the offset must be from -14:00 to +14:00"
            : null;
        if (problem is not null)
        {
            throw new FormatException($"{Quote(text)} is not a valid date and time: {problem}.");
        }

        // Up to seven digits of the fraction are 100-nanosecond ticks; any further digits are dropped.
        var fraction = match.Groups["fraction"].Value;
        var fractionTicks = fraction.Length == 0
            ? 0
            : long.Parse(fraction.Length >= 7 ? fraction[..7] : fraction.PadRight(7, '0'), CultureInfo.InvariantCulture);
        var offset = new TimeSpan(offsetHours, offsetMinutes, 0);
        if (match.Groups["sign"].Value == "-")
        {
            offset = -offset;
        }

        var utcTicks = new DateTime(year, month, day, hour, minute, second).Ticks + fractionTicks - offset.Ticks;
        if (utcTicks < DateTime.MinValue.Ticks || utcTicks > DateTime.MaxValue.Ticks)
        {
            throw new FormatException($"{Quote(text)} is not a valid date and time: it is outside years 0001 to 9999 in UTC.");
        }

        return new TimeInput(new DateTimeOffset(utcTicks, TimeSpan.Zero), TimeInputKind.Iso8601);
    }

    /// <summary>Reads a group of ASCII digits; 0 when the group did not take part in the match.</summary>
    private static int Number(Match match, string group) =>
        match.Groups[group] is { Success: true } value ? int.Parse(value.ValueSpan, CultureInfo.InvariantCulture) : 0;

    /// <summary>Quotes a value for an error message, escaped as in JSON so that control characters cannot drive the terminal.</summary>
    private static string Quote(string text)
    {
        if (text.Length > MaxQuotedLength)
        {
            var length = char.IsHighSurrogate(text[MaxQuotedLength - 1]) ? MaxQuotedLength - 1 : MaxQuotedLength;
            text = text[..length] + "...";
        }

        return $"'{JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}'";
    }

    // ASCII digits only: \d would also match other scripts' digits, which int.Parse rejects.
    [GeneratedRegex(@"\A[+-]?[0-9]+(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnixTimestampPattern();

    [GeneratedRegex(
        @"\A(?<year>[0-9]{4})-(?<month>[0-9]{2})-(?<day>[0-9]{2})" +
        @"(?:[Tt ](?<hour>[0-9]{2}):(?<minute>[0-9]{2})(?::(?<second>[0-9]{2})(?:[.,](?<fraction>[0-9]+))?)?" +
        @"(?:[Zz]|(?<sign>[+-])(?<offsetHours>[0-9]{2})(?::?(?<offsetMinutes>[0-9]{2}))?)?)?\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Iso8601Pattern();
}
