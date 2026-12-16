using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using DevKit.Core.Hashing;

namespace DevKit.Cli.Commands;

/// <summary>
/// <c>devkit hash hmac</c>. The key never comes from an argument value, which would leave it in shell history and
/// process listings, and no message ever includes it.
/// </summary>
internal static class HmacCommand
{
    /// <summary>Key files larger than this are refused: no real key is that big, but a wrong path may be.</summary>
    internal const int MaxKeyFileBytes = 64 * 1024;

    private const string EnvSource = "the environment variable named by --key-env";
    private const string FileSource = "the key file";

    public static Command Create(CliConsole console)
    {
        var input = Symbols.Input("File to authenticate (any bytes)");
        var algorithm = new Option<string?>("--algorithm", "-a") { Description = "Hash function (default: sha256)" };
        algorithm.AcceptOnlyFromAmong([.. Hmac.AlgorithmNames]);
        var keyEnv = new Option<string?>("--key-env")
        {
            HelpName = "variable",
            Description = "Read the key from this environment variable (give its name, not the key)",
        };
        var keyFile = new Option<string?>("--key-file")
        {
            HelpName = "file",
            Description = "Read the key from this file (raw bytes; one trailing line break is dropped); - reads standard input",
        };
        var keyEncoding = new Option<string?>("--key-encoding")
        {
            Description = "How the key is written: utf8 (default: the text or bytes as they are), hex or base64",
        };
        keyEncoding.AcceptOnlyFromAmong([.. Hmac.KeyEncodingNames]);
        var noTrim = new Option<bool>("--no-trim") { Description = "Keep a trailing line break in the key file as part of the key" };
        var base64 = new Option<bool>("--base64") { Description = "Print the HMAC as Base64 instead of lowercase hex" };
        var verify = new Option<string?>("--verify")
        {
            HelpName = "signature",
            Description = "Check the input against this hex or Base64 signature, such as sha256=<hex>, in constant time (exit code 1 if it does not match)",
        };
        // Not offered, but recognised: otherwise "--key <secret>" would parse as an input path plus an unexpected
        // argument, and the parse error would print the secret.
        var plainKey = new Option<string?>("--key") { Hidden = true };
        var command = new Command("hmac", "Compute or verify an HMAC with a key read from an environment variable or a file")
        {
            input,
            algorithm,
            keyEnv,
            keyFile,
            keyEncoding,
            noTrim,
            base64,
            verify,
            plainKey,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var path = parse.GetValue(input);
            var signature = parse.GetValue(verify);
            var variable = parse.GetValue(keyEnv);
            var file = parse.GetValue(keyFile);
            if (parse.GetResult(plainKey) is not null)
            {
                throw new UsageException(
                    "the key cannot be an argument, where shell history and process lists would keep it; use --key-env <variable> or --key-file <file>.");
            }

            if (signature is not null && parse.GetValue(base64))
            {
                throw new UsageException("--base64 only changes how the HMAC is printed; it cannot be combined with --verify.");
            }

            if ((variable is null) == (file is null))
            {
                throw new UsageException(variable is null
                    ? "no key: pass --key-env <variable> or --key-file <file> (the key itself is never an argument)."
                    : "use either --key-env or --key-file, not both.");
            }

            if (parse.GetValue(noTrim) && file is null)
            {
                throw new UsageException("--no-trim applies only to --key-file.");
            }

            if (file == CliIO.StdioPath && CliIO.IsStdio(path))
            {
                throw new UsageException("standard input cannot hold both the key and the input; pass the input as a file.");
            }

            var kind = Hmac.TryParseAlgorithm(parse.GetValue(algorithm), out var named) ? named : HmacAlgorithm.Sha256;
            var encoding = Hmac.TryParseKeyEncoding(parse.GetValue(keyEncoding), out var given) ? given : HmacKeyEncoding.Utf8;
            var key = variable is not null
                ? DecodeKey(ReadVariable(variable, console), encoding, EnvSource)
                : DecodeKey(await ReadKeyFileAsync(file!, console, ct), encoding, FileSource, trim: !parse.GetValue(noTrim));
            try
            {
                await using var source = CliIO.OpenInput(path, console);
                var name = path ?? CliIO.StdioPath;
                byte[] expected = [];
                if (signature is not null && !Hmac.TryParseSignature(signature, kind, out expected, out var problem))
                {
                    console.Error.WriteLine($"MISMATCH: {name} does not match the signature ({Hmac.DisplayName(kind)}): {problem}");
                    return ExitCodes.Failure;
                }

                var mac = await Hmac.ComputeAsync(source, key, kind, ct);
                if (signature is null)
                {
                    console.Out.WriteLine(parse.GetValue(base64) ? Convert.ToBase64String(mac) : Convert.ToHexStringLower(mac));
                    return ExitCodes.Success;
                }

                if (Hmac.Matches(mac, expected))
                {
                    console.Out.WriteLine($"OK: {name} matches the signature ({Hmac.DisplayName(kind)})");
                    return ExitCodes.Success;
                }

                console.Error.WriteLine($"MISMATCH: {name} does not match the signature ({Hmac.DisplayName(kind)})");
                return ExitCodes.Failure;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        });
        return command;
    }

    private static byte[] ReadVariable(string name, CliConsole console)
    {
        // The name is never echoed: someone who passes the key itself by mistake must not see it in an error or a log.
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new UsageException("--key-env needs the name of an environment variable.");
        }

        var value = console.GetEnvironmentVariable(name)
            ?? throw new UsageException(
                $"{EnvSource} is not set; pass the variable's name, such as --key-env WEBHOOK_SECRET, not the key itself.");
        return Encoding.UTF8.GetBytes(value);
    }

    private static async Task<byte[]> ReadKeyFileAsync(string path, CliConsole console, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxKeyFileBytes + 1];
        try
        {
            int read;
            await using (var stream = CliIO.OpenInput(path, console))
            {
                read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
            }

            if (read > MaxKeyFileBytes)
            {
                throw new UsageException($"{FileSource} is larger than {MaxKeyFileBytes / 1024} KiB; is it the right file?");
            }

            return buffer[..read];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static byte[] DecodeKey(byte[] content, HmacKeyEncoding encoding, string source, bool trim = false)
    {
        try
        {
            var text = trim ? Hmac.TrimTrailingNewline(content) : content;
            if (text.IsEmpty)
            {
                throw new UsageException($"{source} is empty.");
            }

            if (!Hmac.TryDecodeKey(text, encoding, out var key))
            {
                throw new UsageException(encoding == HmacKeyEncoding.Hex
                    ? $"{source} is not valid hex (--key-encoding hex)."
                    : $"{source} is not valid Base64 (--key-encoding base64).");
            }

            return key;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(content);
        }
    }
}
