using System.CommandLine;
using DevKit.Core.Urls;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit url encode | decode | parse | build</c>.</summary>
internal static class UrlCommands
{
    public static Command Create(CliConsole console) => new("url", "Percent-encode, decode, parse and build URLs")
    {
        Encode(console),
        Decode(console),
        Parse(console),
        Build(console),
    };

    private static Argument<string?> Value(string what) => new("value")
    {
        Description = $"{what}; omit or use - to read standard input (one trailing newline is dropped)",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static Command Encode(CliConsole console)
    {
        var value = Value("Text to encode");
        var command = new Command("encode", "Percent-encode text for use in a URL path segment or query value") { value };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            console.Out.WriteLine(UrlTools.Encode(await CliIO.ReadValueAsync(parse.GetValue(value), console, ct)));
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Decode(CliConsole console)
    {
        var value = Value("Text to decode");
        var command = new Command("decode", "Decode percent-escapes (a + stays a +)") { value };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            console.Out.WriteLine(UrlTools.Decode(await CliIO.ReadValueAsync(parse.GetValue(value), console, ct)));
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Parse(CliConsole console)
    {
        var url = new Argument<string>("url") { Description = "Absolute URL" };
        var json = new Option<bool>("--json") { Description = "Print the parts as JSON" };
        var command = new Command("parse", "Split a URL into its parts and decode its query parameters") { url, json };
        CliAction.Set(command, console, (parse, _) =>
        {
            var parts = UrlTools.Parse(parse.GetValue(url)!);
            if (parse.GetValue(json))
            {
                CliJson.Write(console.Out, parts, CliJson.Context.UrlParts);
                return Task.FromResult(ExitCodes.Success);
            }

            var output = console.Out;
            output.WriteLine($"Scheme:   {parts.Scheme}");
            output.WriteLine($"Host:     {parts.Host}");
            output.WriteLine($"Port:     {parts.Port}{(parts.IsDefaultPort ? " (default)" : string.Empty)}");
            output.WriteLine($"Path:     {parts.Path}");
            output.WriteLine($"Query:    {parts.Query}");
            output.WriteLine($"Fragment: {parts.Fragment}");
            if (parts.QueryParameters.Count > 0)
            {
                output.WriteLine();
                output.WriteLine("Query parameters:");
                foreach (var parameter in parts.QueryParameters)
                {
                    output.WriteLine($"  {parameter.Name} = {parameter.Value}");
                }
            }

            return Task.FromResult(ExitCodes.Success);
        });
        return command;
    }

    private static Command Build(CliConsole console)
    {
        var baseUrl = new Argument<string>("base") { Description = "Base URL; an existing query and fragment are kept" };
        var pairs = new Argument<string[]>("parameters")
        {
            Description = "Query parameters as name=value (encoded for you)",
            Arity = ArgumentArity.ZeroOrMore,
        };
        var command = new Command("build", "Append encoded query parameters to a URL") { baseUrl, pairs };
        CliAction.Set(command, console, (parse, _) =>
        {
            var parameters = (parse.GetValue(pairs) ?? []).Select(UrlTools.ParsePair).ToList();
            console.Out.WriteLine(UrlTools.AppendQuery(parse.GetValue(baseUrl)!, parameters));
            return Task.FromResult(ExitCodes.Success);
        });
        return command;
    }
}
