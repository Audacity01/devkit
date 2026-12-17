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

        var jsonc = Symbols.Jsonc(
            "Read JSONC, as .NET reads appsettings.json: allow // and /* */ comments, which the output keeps, and trailing commas");
        var check = new Option<bool>("--check")
        {
            Description = "Write nothing; exit with 1 if the input is not already formatted. "
                + "A byte-order mark and CRLF line endings are ignored",
        };
        var command = new Command("format", "Pretty-print JSON (non-ASCII text is kept as-is, not \\u-escaped)")
        {
            input,
            output,
            indent,
            jsonc,
            check,
        };
        command.Validators.Add(result =>
        {
            if (result.GetValue(check) && result.GetValue(output) is not null)
            {
                result.AddError("--check only reports, so it cannot be combined with -o/--output.");
            }
        });
        CliAction.Set(command, console, (parse, ct) =>
        {
            var inputPath = parse.GetValue(input);
            var options = new JsonFormatOptions
            {
                IndentSize = parse.GetValue(indent),
                Syntax = Symbols.SyntaxFor(inputPath, parse.GetValue(jsonc)),
            };
            return parse.GetValue(check)
                ? CheckFormatAsync(console, inputPath, options, ct)
                : RewriteAsync(console, inputPath, parse.GetValue(output), options, ct);
        });
        return command;
    }

    /// <summary>
    /// <c>json format --check</c>: prints <c>formatted</c>, or the first line that differs on standard error with exit
    /// code 1.
    /// </summary>
    private static async Task<int> CheckFormatAsync(
        CliConsole console, string? input, JsonFormatOptions options, CancellationToken cancellationToken)
    {
        JsonFormatCheckResult result;
        await using (var source = CliIO.OpenInput(input, console))
        {
            try
            {
                result = await JsonTools.CheckFormatAsync(source, options, cancellationToken);
            }
            catch (JsonException ex) when (NeedsDescribing(ex, options.Syntax))
            {
                throw Described(ex, options.Syntax);
            }
        }

        var name = input ?? CliIO.StdioPath;
        if (result.IsFormatted)
        {
            console.Out.WriteLine($"{name}: formatted");
            return ExitCodes.Success;
        }

        console.Error.WriteLine($"{name}: not formatted; first difference at line {result.FirstDifferentLine}");
        return ExitCodes.Failure;
    }

    private static Command Minify(CliConsole console)
    {
        var input = Symbols.Input("JSON file");
        var output = Symbols.Output();
        var jsonc = Symbols.Jsonc(
            "Read JSONC, as .NET reads appsettings.json: allow // and /* */ comments and trailing commas, and leave both out, so the output is plain JSON");
        var command = new Command("minify", "Remove all insignificant whitespace from JSON") { input, output, jsonc };
        CliAction.Set(command, console, (parse, ct) =>
        {
            var inputPath = parse.GetValue(input);
            var options = JsonFormatOptions.Minified with { Syntax = Symbols.SyntaxFor(inputPath, parse.GetValue(jsonc)) };
            return RewriteAsync(console, inputPath, parse.GetValue(output), options, ct);
        });
        return command;
    }

    private static Command Validate(CliConsole console)
    {
        var inputs = new Argument<string[]>("inputs")
        {
            Description = "JSON files to check; omit or use - to read standard input",
            Arity = ArgumentArity.ZeroOrMore,
        };
        var jsonc = Symbols.Jsonc(
            "Read JSONC, as .NET reads appsettings.json: allow // and /* */ comments and trailing commas",
            ". appsettings*.json files are also checked as .NET loads configuration: the top level must be an object, "
            + "and no key may be set twice (keys ignore case)");
        var command = new Command("validate", "Check that each input is one valid JSON document (exit code 1 if any is not)")
        {
            inputs,
            jsonc,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var paths = CliIO.PathsOrStdin(parse.GetValue(inputs));
            var exitCode = ExitCodes.Success;
            foreach (var path in paths)
            {
                var syntax = Symbols.SyntaxFor(path, parse.GetValue(jsonc));
                if (syntax == JsonSyntax.Jsonc && !CliIO.IsStdio(path) && Jsonc.IsAppSettingsFileName(path!))
                {
                    if (!await ValidateConfigurationAsync(path!, console, ct))
                    {
                        exitCode = ExitCodes.Failure;
                    }

                    continue;
                }

                JsonValidationResult result;
                await using (var stream = CliIO.OpenInput(path, console))
                {
                    result = await JsonTools.ValidateAsync(stream, syntax, ct);
                }

                var line = $"{path ?? CliIO.StdioPath}: {Describe(result)}";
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
        var jsonc = Symbols.Jsonc("Read JSONC, as .NET reads appsettings.json: allow // and /* */ comments and trailing commas");
        var command = new Command(
            "query",
            "Print what a JSONPath selects, one compact JSON value per line (exit code 1 if nothing matches)")
        {
            path,
            input,
            output,
            raw,
            first,
            jsonc,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var query = parse.GetValue(path)!;
            var inputPath = parse.GetValue(input);
            var options = new JsonQueryOptions
            {
                Raw = parse.GetValue(raw),
                FirstOnly = parse.GetValue(first),
                Syntax = Symbols.SyntaxFor(inputPath, parse.GetValue(jsonc)),
            };

            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            int matches;
            await using (var source = CliIO.OpenInput(inputPath, console))
            {
                try
                {
                    matches = await JsonTools.QueryAsync(source, target.Stream, query, options, ct);
                }
                catch (JsonException ex) when (NeedsDescribing(ex, options.Syntax))
                {
                    throw Described(ex, options.Syntax);
                }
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
        var jsonc = Symbols.Jsonc("Read both inputs as JSONC, as .NET reads appsettings.json: allow // and /* */ comments and trailing commas");
        var command = new Command("diff", "Compare two JSON documents, ignoring formatting and key order (exit code 1 if they differ)")
        {
            left,
            right,
            json,
            jsonc,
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
            using var leftDocument = await ReadForDiffAsync(parse.GetValue(left)!, parse.GetValue(jsonc), console, ct);
            using var rightDocument = await ReadForDiffAsync(parse.GetValue(right)!, parse.GetValue(jsonc), console, ct);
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
    private static async Task<JsonDocument> ReadForDiffAsync(string path, bool jsonc, CliConsole console, CancellationToken cancellationToken)
    {
        var syntax = Symbols.SyntaxFor(path, jsonc);
        await using var stream = CliIO.OpenInput(path, console);
        try
        {
            return await JsonDiff.ReadDocumentAsync(stream, syntax, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw Described(ex, syntax, path);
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
            try
            {
                await JsonTools.FormatAsync(source, target.Stream, options, cancellationToken);
            }
            catch (JsonException ex) when (NeedsDescribing(ex, options.Syntax))
            {
                throw Described(ex, options.Syntax);
            }
        }

        await target.CommitAsync(cancellationToken);
        return ExitCodes.Success;
    }

    /// <summary>
    /// Checks an <c>appsettings*.json</c> file as .NET loads configuration, printing <c>valid JSONC (object)</c> or one
    /// line per problem.
    /// </summary>
    /// <returns>Whether the file is valid.</returns>
    private static async Task<bool> ValidateConfigurationAsync(string path, CliConsole console, CancellationToken cancellationToken)
    {
        JsonConfigurationResult result;
        await using (var stream = CliIO.OpenInput(path, console))
        {
            result = await JsonConfigurationFile.ReadAsync(stream, cancellationToken);
        }

        if (result.IsValid)
        {
            console.Out.WriteLine($"{path}: valid JSONC (object)");
            return true;
        }

        foreach (var problem in result.Problems)
        {
            console.Error.WriteLine($"{path}: {problem.Describe()}");
        }

        return false;
    }

    /// <summary>
    /// Gets whether a parse error needs <see cref="Described"/> rather than the plain "invalid JSON" that
    /// <see cref="CliAction"/> reports: an error in JSONC input, or JSON that is only invalid because of comments or
    /// trailing commas.
    /// </summary>
    private static bool NeedsDescribing(JsonException exception, JsonSyntax syntax) =>
        syntax == JsonSyntax.Jsonc || exception is JsoncOnlyException;

    /// <summary>Wraps a parse error in the message <see cref="Describe"/> gives it, after the input's path if there is one.</summary>
    private static InvalidDataException Described(JsonException exception, JsonSyntax syntax, string? path = null)
    {
        var description = Describe(JsonValidationResult.FromException(exception, syntax));
        return new InvalidDataException(path is null ? description : $"{path}: {description}", exception);
    }

    /// <summary>Describes a result, pointing to <c>--jsonc</c> when the input is valid JSONC but not JSON.</summary>
    private static string Describe(JsonValidationResult result) => result.IsValidJsonc
        ? $"{result.Describe()} It is valid JSONC, though: --jsonc allows comments and trailing commas."
        : result.Describe();
}
