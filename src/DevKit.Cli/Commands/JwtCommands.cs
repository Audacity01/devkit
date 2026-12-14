using System.CommandLine;
using System.Text.Json;
using DevKit.Core.Jwt;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit jwt decode</c>.</summary>
internal static class JwtCommands
{
    public static Command Create(CliConsole console) => new("jwt", "Decode JSON Web Tokens (signatures are NOT verified)")
    {
        Decode(console),
    };

    private static Command Decode(CliConsole console)
    {
        var token = new Argument<string?>("token")
        {
            Description = "JWT to decode, optionally prefixed with 'Bearer '; omit or use - to read standard input (surrounding whitespace is ignored)",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var json = new Option<bool>("--json") { Description = "Print the header, payload, signature and times as one JSON object" };
        var command = new Command("decode", "Show a JWT's header, payload and iat/nbf/exp times; the signature is NOT verified")
        {
            token,
            json,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var jwt = JwtDecoder.Decode(await CliIO.ReadValueAsync(parse.GetValue(token), console, ct), console.TimeProvider);
            if (parse.GetValue(json))
            {
                CliJson.Write(console.Out, ToOutput(jwt), CliJson.Context.JwtDecodeOutput);
            }
            else
            {
                WriteText(console.Out, jwt);
            }

            foreach (var warning in jwt.Warnings)
            {
                console.Error.WriteLine($"warning: {warning}");
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static void WriteText(TextWriter output, DecodedJwt jwt)
    {
        output.WriteLine("Header:");
        output.WriteLine(JsonSerializer.Serialize(jwt.Header, CliJson.Context.JsonElement));
        output.WriteLine();
        output.WriteLine("Payload:");
        output.WriteLine(JsonSerializer.Serialize(jwt.Payload, CliJson.Context.JsonElement));
        if (jwt.TimeClaims.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Times (UTC):");
            var width = jwt.TimeClaims.Max(claim => claim.Iso8601.Length);
            foreach (var claim in jwt.TimeClaims)
            {
                output.WriteLine($"  {claim.Name}  {claim.Iso8601.PadRight(width)}  {claim.Relative}");
            }
        }

        output.WriteLine();
        output.WriteLine($"Signature (not verified): {(jwt.Signature.Length == 0 ? "none" : jwt.Signature)}");
    }

    private static JwtDecodeOutput ToOutput(DecodedJwt jwt)
    {
        var times = new OrderedDictionary<string, JwtTimeOutput>(StringComparer.Ordinal);
        foreach (var claim in jwt.TimeClaims)
        {
            times.Add(claim.Name, new JwtTimeOutput(claim.Iso8601, claim.Relative));
        }

        return new JwtDecodeOutput(jwt.Header, jwt.Payload, jwt.Signature, SignatureVerified: false, times);
    }
}

/// <summary>The <c>jwt decode --json</c> output.</summary>
/// <param name="Header">The JOSE header.</param>
/// <param name="Payload">The claims set.</param>
/// <param name="Signature">The signature part as it appears in the token; empty for an unsecured JWT.</param>
/// <param name="SignatureVerified">Always <see langword="false"/>: spelled out so that no script mistakes decoding for verifying.</param>
/// <param name="Times">The valid <c>iat</c>, <c>nbf</c> and <c>exp</c> claims, keyed by name.</param>
internal sealed record JwtDecodeOutput(
    JsonElement Header,
    JsonElement Payload,
    string Signature,
    bool SignatureVerified,
    IReadOnlyDictionary<string, JwtTimeOutput> Times);

/// <summary>One time claim in the <c>jwt decode --json</c> output.</summary>
/// <param name="Utc">The time in ISO 8601 form, such as <c>2018-01-18T01:30:22Z</c>.</param>
/// <param name="Relative">The time relative to now, such as <c>expired 5 minutes ago</c>.</param>
internal sealed record JwtTimeOutput(string Utc, string Relative);
