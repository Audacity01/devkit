using System.CommandLine;
using DevKit.Core.Codecs;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit base64 encode | decode</c>.</summary>
internal static class Base64Commands
{
    public static Command Create(CliConsole console) => new("base64", "Encode and decode Base64 or base64url, streaming any size of input")
    {
        Encode(console),
        Decode(console),
    };

    private static Command Encode(CliConsole console)
    {
        var input = Symbols.Input("File to encode (any bytes)");
        var output = Symbols.Output();
        var url = new Option<bool>("--url")
        {
            Description = "Encode as base64url (RFC 4648): - and _ instead of + and /, without = padding",
        };
        var command = new Command("encode", "Encode bytes as one line of Base64") { input, output, url };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            await using (var source = CliIO.OpenInput(parse.GetValue(input), console))
            {
                await Base64Codec.EncodeAsync(source, target.Stream, Variant(parse.GetValue(url)), ct);
            }

            await target.CommitAsync(ct);
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Decode(CliConsole console)
    {
        var input = Symbols.Input("Base64 text (line breaks and spaces are ignored)");
        var output = Symbols.Output();
        var url = new Option<bool>("--url")
        {
            Description = "Decode base64url (RFC 4648): - and _ instead of + and /, with or without = padding",
        };
        var command = new Command("decode", "Decode Base64 back to the original bytes") { input, output, url };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            await using var target = OutputTarget.Open(parse.GetValue(output), console);
            await using (var source = CliIO.OpenInput(parse.GetValue(input), console))
            {
                await Base64Codec.DecodeAsync(source, target.Stream, Variant(parse.GetValue(url)), ct);
            }

            await target.CommitAsync(ct);
            return ExitCodes.Success;
        });
        return command;
    }

    private static Base64Variant Variant(bool url) => url ? Base64Variant.Url : Base64Variant.Standard;
}
