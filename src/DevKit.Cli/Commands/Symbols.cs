using System.CommandLine;
using System.CommandLine.Parsing;

namespace DevKit.Cli.Commands;

/// <summary>Arguments and options shared by several commands, so their names and help text stay consistent.</summary>
internal static class Symbols
{
    /// <summary>An optional input path; omitted or <c>-</c> means standard input.</summary>
    public static Argument<string?> Input(string what = "Input file") => new("input")
    {
        Description = $"{what}; omit or use - to read standard input",
        Arity = ArgumentArity.ZeroOrOne,
    };

    /// <summary><c>-o, --output</c>: write to a file instead of standard output.</summary>
    public static Option<string?> Output() => new("--output", "-o")
    {
        HelpName = "file",
        Description = "Write to this file instead of standard output (replaced only when the command succeeds)",
    };

    /// <summary><c>-d, --delimiter</c>: the CSV field separator.</summary>
    public static Option<char> Delimiter() => new("--delimiter", "-d")
    {
        HelpName = "char",
        Description = "Field delimiter: one character, or 'tab'",
        DefaultValueFactory = _ => ',',
        CustomParser = ParseDelimiter,
    };

    private static char ParseDelimiter(ArgumentResult result)
    {
        var token = result.Tokens.Count == 1 ? result.Tokens[0].Value : string.Empty;
        char? delimiter = token switch
        {
            "tab" or "\\t" or "\t" => '\t',
            { Length: 1 } when token[0] is not ('"' or '\r' or '\n') => token[0],
            _ => null,
        };

        if (delimiter is null)
        {
            result.AddError($"'{token}' is not a valid delimiter: use one character other than a quote, or 'tab'.");
            return ',';
        }

        return delimiter.Value;
    }
}
