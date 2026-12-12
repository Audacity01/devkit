using System.CommandLine;
using DevKit.Core.Json;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit json format | minify | validate</c>.</summary>
internal static class JsonCommands
{
    public static Command Create(CliConsole console) => new("json", "Format, minify and validate JSON")
    {
        Format(console),
        Minify(console),
        Validate(console),
    };

    private static Command Format(CliConsole console)
    {
        var input = Symbols.Input("JSON file");
        var output = Symbols.Output();
        var indent = new Option<int>("--indent")
        {
            HelpName = "spaces",
            Description = $"Spaces per indentation level (0-{JsonTools.MaxIndentSize})",
            DefaultValueFactory = _ => 2,
        };
        indent.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<int>() is < 0 or > JsonTools.MaxIndentSize)
            {
                result.AddError($"--indent must be between 0 and {JsonTools.MaxIndentSize}.");
            }
        });

        var command = new Command("format", "Pretty-print JSON (non-ASCII text is kept as-is, not \\u-escaped)")
        {
            input,
            output,
            indent,
        };
        CliAction.Set(command, console, (parse, ct) => RewriteAsync(
            console, parse.GetValue(input), parse.GetValue(output), new JsonFormatOptions { IndentSize = parse.GetValue(indent) }, ct));
        return command;
    }

    private static Command Minify(CliConsole console)
    {
        var input = Symbols.Input("JSON file");
        var output = Symbols.Output();
        var command = new Command("minify", "Remove all insignificant whitespace from JSON") { input, output };
        CliAction.Set(command, console, (parse, ct) => RewriteAsync(
            console, parse.GetValue(input), parse.GetValue(output), JsonFormatOptions.Minified, ct));
        return command;
    }

    private static Command Validate(CliConsole console)
    {
        var inputs = new Argument<string[]>("inputs")
        {
            Description = "JSON files to check; omit or use - to read standard input",
            Arity = ArgumentArity.ZeroOrMore,
        };
        var command = new Command("validate", "Check that each input is one valid JSON document (exit code 1 if any is not)")
        {
            inputs,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var paths = CliIO.PathsOrStdin(parse.GetValue(inputs));
            var exitCode = ExitCodes.Success;
            foreach (var path in paths)
            {
                JsonValidationResult result;
                await using (var stream = CliIO.OpenInput(path, console))
                {
                    result = await JsonTools.ValidateAsync(stream, ct);
                }

                var line = $"{path ?? CliIO.StdioPath}: {result.Describe()}";
                if (result.IsValid)
                {
                    console.Out.WriteLine(line);
                }
                else
                {
                    console.Error.WriteLine(line);
                    exitCode = ExitCodes.Failure;
                }
            }

            return exitCode;
        });
        return command;
    }

    private static async Task<int> RewriteAsync(
        CliConsole console, string? input, string? output, JsonFormatOptions options, CancellationToken cancellationToken)
    {
        await using var target = OutputTarget.Open(output, console);
        await using (var source = CliIO.OpenInput(input, console))
        {
            await JsonTools.FormatAsync(source, target.Stream, options, cancellationToken);
        }

        await target.CommitAsync(cancellationToken);
        return ExitCodes.Success;
    }
}
