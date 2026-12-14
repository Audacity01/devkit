using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using DevKit.Core.Uuids;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit uuid</c>.</summary>
internal static class UuidCommand
{
    public static Command Create(CliConsole console)
    {
        var version = new Option<int>("--version", "-v")
        {
            Description = "UUID version: 4 (random) or 7 (time-ordered: starts with a timestamp)",
            DefaultValueFactory = _ => (int)UuidVersion.Random,
        };
        version.AcceptOnlyFromAmong("4", "7");

        var count = new Option<int>("--count", "-n")
        {
            Description = $"How many UUIDs to print (1-{UuidGenerator.MaxCount})",
            DefaultValueFactory = _ => 1,
            CustomParser = ParseCount,
        };

        var upper = new Option<bool>("--upper") { Description = "Print uppercase hex digits" };
        var noHyphens = new Option<bool>("--no-hyphens") { Description = "Print 32 hex digits without hyphens" };
        var command = new Command("uuid", "Generate random (version 4) or time-ordered (version 7) UUIDs, one per line")
        {
            version,
            count,
            upper,
            noHyphens,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var options = new UuidOptions
            {
                Version = (UuidVersion)parse.GetValue(version),
                Count = parse.GetValue(count),
                UpperCase = parse.GetValue(upper),
                Hyphens = !parse.GetValue(noHyphens),
            };

            // Buffered, unlike console.Out, which flushes on every write: up to 10,000 lines become a few writes.
            await using var output = new StreamWriter(console.StandardOutput, CliConsole.Utf8NoBom, bufferSize: 16384, leaveOpen: true);
            await UuidGenerator.WriteAsync(output, options, console.TimeProvider, ct);
            return ExitCodes.Success;
        });
        return command;
    }

    // A custom parser rather than a validator: a validator that reads the value throws when the text is not a number.
    private static int ParseCount(ArgumentResult result)
    {
        var token = result.Tokens.Count == 1 ? result.Tokens[0].Value : string.Empty;
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            && count is >= 1 and <= UuidGenerator.MaxCount)
        {
            return count;
        }

        result.AddError($"'{token}' is not a valid count: use a whole number from 1 to {UuidGenerator.MaxCount}.");
        return 1;
    }
}
