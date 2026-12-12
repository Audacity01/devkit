using System.CommandLine;
using DevKit.Core.Csv;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit csv to-json | from-json | stats</c>.</summary>
internal static class CsvCommands
{
    public static Command Create(CliConsole console) => new("csv", "Convert between CSV (RFC 4180) and JSON, and summarise CSV files")
    {
        ToJson(console),
        FromJson(console),
        Stats(console),
    };

    private static Command ToJson(CliConsole console)
    {
        var input = Symbols.Input("CSV file with a header row");
        var output = Symbols.Output();
        var delimiter = Symbols.Delimiter();
        var compact = new Option<bool>("--compact") { Description = "Write the JSON on one line" };
        var command = new Command("to-json", "Convert CSV to a JSON array of objects keyed by the header row (values stay strings)")
        {
            input,
            output,
            delimiter,
            compact,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            CsvToJsonResult result;
            using (var reader = CliIO.OpenTextInput(parse.GetValue(input), console))
            {
                result = await CsvConverter.CsvToJsonAsync(
                    reader, target.Stream, parse.GetValue(delimiter), indented: !parse.GetValue(compact), ct);
            }

            await target.CommitAsync(ct);

            foreach (var rename in result.RenamedColumns)
            {
                console.Error.WriteLine($"warning: renamed column {rename}");
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static Command FromJson(CliConsole console)
    {
        var input = Symbols.Input("JSON file holding an array of objects");
        var output = Symbols.Output();
        var delimiter = Symbols.Delimiter();
        var command = new Command("from-json", "Convert a JSON array of objects to CSV; the header is the union of all keys")
        {
            input,
            output,
            delimiter,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            await using (var source = CliIO.OpenInput(parse.GetValue(input), console))
            await using (var writer = target.CreateTextWriter())
            {
                await CsvConverter.JsonToCsvAsync(source, writer, parse.GetValue(delimiter), ct);
            }

            await target.CommitAsync(ct);
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Stats(CliConsole console)
    {
        var input = Symbols.Input("CSV file with a header row");
        var delimiter = Symbols.Delimiter();
        var json = new Option<bool>("--json") { Description = "Print the statistics as JSON" };
        var command = new Command("stats", "Count rows, and per column the empty values and the longest value")
        {
            input,
            delimiter,
            json,
        };
        CliAction.Set(command, console, (parse, ct) =>
        {
            CsvStats stats;
            using (var reader = CliIO.OpenTextInput(parse.GetValue(input), console))
            {
                stats = CsvConverter.GetStats(reader, parse.GetValue(delimiter), ct);
            }

            if (parse.GetValue(json))
            {
                CliJson.Write(console.Out, stats, CliJson.Context.CsvStats);
            }
            else
            {
                WriteTable(console.Out, stats);
            }

            return Task.FromResult(ExitCodes.Success);
        });
        return command;
    }

    private static void WriteTable(TextWriter output, CsvStats stats)
    {
        output.WriteLine($"Rows:    {stats.Rows}");
        output.WriteLine($"Columns: {stats.Columns.Count}");
        if (stats.Columns.Count == 0)
        {
            return;
        }

        var nameWidth = Math.Max("Column".Length, stats.Columns.Max(c => c.Name.Length));
        output.WriteLine();
        output.WriteLine($"{"#",3}  {"Column".PadRight(nameWidth)}  {"Empty",8}  {"Longest",8}");
        for (var i = 0; i < stats.Columns.Count; i++)
        {
            var column = stats.Columns[i];
            output.WriteLine($"{i + 1,3}  {column.Name.PadRight(nameWidth)}  {column.Empty,8}  {column.MaxLength,8}");
        }
    }
}
