using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using DevKit.Cli.Commands;

namespace DevKit.Cli;

/// <summary>Builds the <c>devkit</c> command tree and runs it against a <see cref="CliConsole"/>.</summary>
internal static class DevKitApp
{
    // Response files are off: "@" is ordinary text for a find-and-replace tool, not a file to expand.
    private static readonly ParserConfiguration s_parserConfiguration = new() { ResponseFileTokenReplacer = null };

    /// <summary>Builds the root command.</summary>
    public static Command BuildRootCommand(CliConsole console)
    {
        var root = new Command("devkit", "Everyday developer utilities: JSON, CSV, Base64, checksums, URLs, JWTs, UUIDs, times and find-and-replace.")
        {
            ConfigCommands.Create(console),
            JsonCommands.Create(console),
            CsvCommands.Create(console),
            Base64Commands.Create(console),
            HashCommands.Create(console),
            UrlCommands.Create(console),
            JwtCommands.Create(console),
            UuidCommand.Create(console),
            TimeCommand.Create(console),
            ReplaceCommand.Create(console),
        };
        root.Options.Add(new HelpOption());
        root.Options.Add(new VersionOption());
        return root;
    }

    /// <summary>Parses <paramref name="args"/> and runs the selected command.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="console">The streams to use.</param>
    /// <param name="helpWidth">A fixed help width (tests use one); the terminal width otherwise.</param>
    /// <param name="cancellationToken">Cancels the command; Ctrl+C also does.</param>
    /// <returns>The process exit code; see <see cref="ExitCodes"/>.</returns>
    public static async Task<int> RunAsync(
        string[] args, CliConsole console, int? helpWidth = null, CancellationToken cancellationToken = default)
    {
        var root = BuildRootCommand(console);
        if (helpWidth is { } width && root.Options.OfType<HelpOption>().Single().Action is HelpAction help)
        {
            help.MaxWidth = width;
        }

        var configuration = new InvocationConfiguration { Output = console.Out, Error = console.Error };
        if (args.Length == 0)
        {
            await root.Parse(["--help"], s_parserConfiguration).InvokeAsync(configuration, cancellationToken);
            return ExitCodes.Usage;
        }

        var parseResult = root.Parse(args, s_parserConfiguration);
        if (parseResult.Errors.Count > 0)
        {
            foreach (var error in parseResult.Errors)
            {
                console.Error.WriteLine($"error: {error.Message}");
            }

            console.Error.WriteLine($"Run '{CommandPath(parseResult.CommandResult)} --help' for usage.");
            return ExitCodes.Usage;
        }

        return await parseResult.InvokeAsync(configuration, cancellationToken);
    }

    private static string CommandPath(CommandResult result)
    {
        var names = new List<string>();
        for (SymbolResult? current = result; current is not null; current = current.Parent)
        {
            if (current is CommandResult command)
            {
                names.Add(command.Command.Name);
            }
        }

        names.Reverse();
        return string.Join(' ', names);
    }
}
