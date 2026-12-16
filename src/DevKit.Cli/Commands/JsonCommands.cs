using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.Json;
using DevKit.Core.Json;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit json format | minify | validate | query | diff</c>.</summary>
internal static class JsonCommands
{
    public static Command Create(CliConsole console) => new("json", "Format, minify, validate, query and compare JSON")
    {
        Format(console),
        Minify(console),
        Validate(console),
        Query(console),
        Diff(console),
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

    private static Command Query(CliConsole console)
    {
        var path = new Argument<JsonPath>("path")
        {
            Description = "JSONPath such as '$.items[0].name' (quote it for the shell): $ is the root, then .name or ['name'], "
                + "[0] or [-1] (from the end), .* or [*] (every member or element), and .. before any of them (at any depth)",
            CustomParser = ParsePath,
        };
        var input = Symbols.Input("JSON file");
        var output = Symbols.Output();
        var raw = new Option<bool>("--raw", "-r") { Description = "Print strings as plain text, without quotes or escapes; other values stay JSON" };
        var first = new Option<bool>("--first") { Description = "Print only the first match" };
        var command = new Command(
            "query",
            "Print what a JSONPath selects, one compact JSON value per line (exit code 1 if nothing matches)")
        {
            path,
            input,
            output,
            raw,
            first,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var query = parse.GetValue(path)!;
            var inputPath = parse.GetValue(input);
            var options = new JsonQueryOptions { Raw = parse.GetValue(raw), FirstOnly = parse.GetValue(first) };

            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            int matches;
            await using (var source = CliIO.OpenInput(inputPath, console))
            {
                matches = await JsonTools.QueryAsync(source, target.Stream, query, options, ct);
            }

            if (matches == 0)
            {
                // Like grep: no match is exit code 1, so scripts can test for it; an -o file is left untouched.
                var where = CliIO.IsStdio(inputPath) ? "standard input" : inputPath;
                console.Error.WriteLine($"no match: {query} selects nothing in {where}");
                return ExitCodes.Failure;
            }

            await target.CommitAsync(ct);
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Diff(CliConsole console)
    {
        var left = new Argument<string>("left") { Description = "First (old) JSON file; - reads standard input" };
        var right = new Argument<string>("right") { Description = "Second (new) JSON file; - reads standard input, but not for both" };
        var json = new Option<bool>("--json")
        {
            Description = "Print the differences as a JSON array of {op, path, left, right} objects instead of +, - and ~ lines",
        };
        var command = new Command("diff", "Compare two JSON documents, ignoring formatting and key order (exit code 1 if they differ)")
        {
            left,
            right,
            json,
        };
        command.Validators.Add(result =>
        {
            if (result.GetValue(left) == CliIO.StdioPath && result.GetValue(right) == CliIO.StdioPath)
            {
                result.AddError("only one of <left> and <right> can be - (standard input).");
            }
        });
        CliAction.Set(command, console, async (parse, ct) =>
        {
            using var leftDocument = await ReadForDiffAsync(parse.GetValue(left)!, console, ct);
            using var rightDocument = await ReadForDiffAsync(parse.GetValue(right)!, console, ct);
            var differences = JsonDiff.Compare(leftDocument.RootElement, rightDocument.RootElement, ct);
            var count = parse.GetValue(json)
                ? await JsonDiff.WriteJsonAsync(differences, console.StandardOutput, ct)
                : await JsonDiff.WriteTextAsync(differences, console.StandardOutput, ct);
            return count == 0 ? ExitCodes.Success : ExitCodes.Failure;
        });
        return command;
    }

    // A custom parser, so an invalid path is a usage error (exit code 2) reported with the command's help hint.
    private static JsonPath? ParsePath(ArgumentResult result)
    {
        var token = result.Tokens.Count == 1 ? result.Tokens[0].Value : string.Empty;
        try
        {
            return JsonPath.Parse(token);
        }
        catch (JsonPathException ex)
        {
            result.AddError($"invalid path '{token}' at column {ex.Column}: {ex.Reason}.");
            return null;
        }
    }

    /// <summary>
    /// Reads one side of a diff. Invalid JSON, and valid JSON that cannot be compared (a repeated property name or an
    /// unpaired surrogate escape), are reported with the path they came from. Only invalid JSON is called invalid, so
    /// the message never contradicts <c>json validate</c>.
    /// </summary>
    private static async Task<JsonDocument> ReadForDiffAsync(string path, CliConsole console, CancellationToken cancellationToken)
    {
        await using var stream = CliIO.OpenInput(path, console);
        try
        {
            return await JsonDiff.ReadDocumentAsync(stream, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path}: {JsonValidationResult.FromException(ex).Describe()}", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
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
