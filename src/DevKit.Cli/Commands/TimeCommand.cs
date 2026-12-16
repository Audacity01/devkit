using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using DevKit.Core.Time;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit time</c>.</summary>
internal static class TimeCommand
{
    public static Command Create(CliConsole console)
    {
        var value = new Argument<string?>("value")
        {
            Description = "Unix seconds or milliseconds (told apart by size; see --unit), or an ISO 8601 date and time such as "
                + "2026-12-14T05:00:00Z or 2026-12-14T10:30+05:30 (read as UTC without an offset); omit for the current "
                + "time, or use - to read standard input",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var zone = new Option<NamedTimeZone?>("--tz")
        {
            HelpName = "zone",
            Description = "Time zone to show the time in: an IANA ID such as Asia/Kolkata, a Windows ID such as "
                + "'India Standard Time', or UTC (default: this computer's time zone)",
            CustomParser = ParseZone,
        };
        var unit = new Option<string?>("--unit")
        {
            Description = $"Read a number as Unix seconds (s) or milliseconds (ms) instead of telling them apart by size "
                + $"(below {TimeConverter.MillisecondsThreshold.ToString("N0", CultureInfo.InvariantCulture)} is seconds)",
        };
        unit.AcceptOnlyFromAmong("s", "ms");
        var json = new Option<bool>("--json") { Description = "Print the result as one JSON object" };
        var command = new Command(
            "time", "Convert a Unix timestamp or ISO 8601 time to UTC, a time zone and relative time (the current time by default)")
        {
            value,
            zone,
            unit,
            json,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var text = parse.GetValue(value);
            var unitOfNumbers = parse.GetValue(unit) switch
            {
                "s" => UnixTimeUnit.Seconds,
                "ms" => UnixTimeUnit.Milliseconds,
                _ => (UnixTimeUnit?)null,
            };
            if (unitOfNumbers is not null && text is null)
            {
                throw new UsageException("--unit applies only when the value is a Unix timestamp.");
            }

            // Without a value the tool shows the current time, so standard input is read only for an explicit '-'.
            if (CliIO.IsStdio(text) && text is not null)
            {
                text = await CliIO.ReadValueAsync(text, console, ct);
            }

            var target = parse.GetValue(zone) ?? NamedTimeZone.Of(console.TimeProvider.LocalTimeZone);
            var conversion = TimeConverter.Convert(text, target, console.TimeProvider, unitOfNumbers);
            if (unitOfNumbers is not null && conversion.InputKind == TimeInputKind.Iso8601)
            {
                throw new UsageException("--unit applies only when the value is a Unix timestamp.");
            }

            if (parse.GetValue(json))
            {
                CliJson.Write(console.Out, ToOutput(conversion), CliJson.Context.TimeOutput);
            }
            else
            {
                WriteText(console.Out, conversion);
            }

            return ExitCodes.Success;
        });
        return command;
    }

    // A custom parser, so that an unknown zone is reported like any other bad option value, with the help hint.
    private static NamedTimeZone? ParseZone(ArgumentResult result)
    {
        var token = result.Tokens.Count == 1 ? result.Tokens[0].Value : string.Empty;
        if (TimeZoneLookup.TryFind(token, out var zone))
        {
            return zone;
        }

        result.AddError(
            $"'{token}' is not a time zone this system knows: use an IANA ID such as Europe/London, a Windows ID such as "
            + "'GMT Standard Time', or UTC.");
        return null;
    }

    private static void WriteText(TextWriter output, TimeConversion conversion)
    {
        var zone = conversion.IsDaylightSavingTime ? $"{conversion.ZoneId}, daylight saving time" : conversion.ZoneId;
        output.WriteLine($"UTC:      {conversion.UtcIso8601}");
        output.WriteLine($"Zone:     {conversion.ZoneIso8601} ({zone})");
        output.WriteLine($"Unix s:   {conversion.UnixSeconds.ToString(CultureInfo.InvariantCulture)}");
        output.WriteLine($"Unix ms:  {conversion.UnixMilliseconds.ToString(CultureInfo.InvariantCulture)}");
        output.WriteLine($"Relative: {conversion.Relative}");
    }

    private static TimeOutput ToOutput(TimeConversion conversion) => new(
        conversion.InputKind switch
        {
            TimeInputKind.UnixSeconds => "unixSeconds",
            TimeInputKind.UnixMilliseconds => "unixMilliseconds",
            TimeInputKind.Iso8601 => "iso8601",
            _ => "now",
        },
        conversion.UtcIso8601,
        new TimeZoneOutput(conversion.ZoneId, conversion.ZoneIso8601, conversion.UtcOffset, conversion.IsDaylightSavingTime),
        conversion.UnixSeconds,
        conversion.UnixMilliseconds,
        conversion.Relative);
}

/// <summary>The <c>time --json</c> output.</summary>
/// <param name="Input">How the value was read: <c>now</c>, <c>unixSeconds</c>, <c>unixMilliseconds</c> or <c>iso8601</c>.</param>
/// <param name="Utc">The time in ISO 8601 UTC form, such as <c>2026-12-14T05:00:00Z</c>.</param>
/// <param name="Zone">The time in the chosen time zone.</param>
/// <param name="UnixSeconds">Whole seconds since 1970-01-01T00:00:00Z, rounded down.</param>
/// <param name="UnixMilliseconds">Whole milliseconds since 1970-01-01T00:00:00Z, rounded down.</param>
/// <param name="Relative">The time relative to now, such as <c>3 hours ago</c>, <c>in 2 days</c> or <c>now</c>.</param>
internal sealed record TimeOutput(
    string Input,
    string Utc,
    TimeZoneOutput Zone,
    long UnixSeconds,
    long UnixMilliseconds,
    string Relative);

/// <summary>The time in one zone, in the <c>time --json</c> output.</summary>
/// <param name="Id">The zone's ID, such as <c>Asia/Kolkata</c>.</param>
/// <param name="Time">The local time with its offset, such as <c>2026-12-14T10:30:00+05:30</c>.</param>
/// <param name="UtcOffset">The offset from UTC, such as <c>+05:30</c>.</param>
/// <param name="IsDaylightSavingTime">Whether daylight saving time is in effect then.</param>
internal sealed record TimeZoneOutput(string Id, string Time, string UtcOffset, bool IsDaylightSavingTime);
