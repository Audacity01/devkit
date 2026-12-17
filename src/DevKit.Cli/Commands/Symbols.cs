using System.CommandLine;
using System.CommandLine.Parsing;
using DevKit.Core.Json;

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

    /// <summary>
    /// <c>--jsonc</c>: read the input as JSON with comments, the way .NET reads <c>appsettings.json</c>. Files named like
    /// .NET's own JSONC files are read that way without it; see <see cref="Jsonc.IsJsoncFileName"/>.
    /// </summary>
    /// <param name="what">What the option does for this command, as a sentence without a final period.</param>
    /// <param name="more">Text to add after the sentence that says when the option is on by default.</param>
    public static Option<bool> Jsonc(string what, string more = "") => new("--jsonc")
    {
        Description = $"{what}. On by default for appsettings*.json, launchSettings.json and *.jsonc files{more}",
    };

    /// <summary>Gets the dialect to read <paramref name="path"/> in: JSONC with <c>--jsonc</c> or a JSONC file name, else strict JSON.</summary>
    public static JsonSyntax SyntaxFor(string? path, bool jsonc) =>
        jsonc || (!CliIO.IsStdio(path) && Core.Json.Jsonc.IsJsoncFileName(path!)) ? JsonSyntax.Jsonc : JsonSyntax.Strict;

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
