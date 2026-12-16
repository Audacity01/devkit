using System.CommandLine;
using DevKit.Core.Hashing;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit hash compute | verify | compare | hmac</c>.</summary>
internal static class HashCommands
{
    public static Command Create(CliConsole console) => new("hash", "Compute, verify and compare file checksums, and compute or verify HMACs")
    {
        Compute(console),
        Verify(console),
        Compare(console),
        HmacCommand.Create(console),
    };

    private static Option<string?> Algorithm(string defaultHint)
    {
        var option = new Option<string?>("--algorithm", "-a") { Description = $"Digest algorithm ({defaultHint})" };
        option.AcceptOnlyFromAmong([.. Checksum.AlgorithmNames]);
        return option;
    }

    private static Command Compute(CliConsole console)
    {
        var inputs = new Argument<string[]>("inputs")
        {
            Description = "Files to hash; omit or use - to read standard input",
            Arity = ArgumentArity.ZeroOrMore,
        };
        var algorithm = Algorithm("default: sha256");
        var command = new Command("compute", "Print '<digest>  <file>' lines, the format sha256sum -c reads") { inputs, algorithm };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var kind = ParseOrDefault(parse.GetValue(algorithm), ChecksumAlgorithm.Sha256);
            WarnIfWeak(console, kind);
            var paths = CliIO.PathsOrStdin(parse.GetValue(inputs));
            foreach (var path in paths)
            {
                var digest = await ComputeAsync(path, kind, console, ct);
                console.Out.WriteLine($"{digest}  {path ?? CliIO.StdioPath}");
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Verify(CliConsole console)
    {
        var input = new Argument<string>("input") { Description = "File to check; - reads standard input" };
        var expected = new Argument<string>("expected") { Description = "The published hex digest" };
        var algorithm = Algorithm("default: inferred from the digest length");
        var command = new Command("verify", "Check a file against a published digest (exit code 1 on a mismatch)")
        {
            input,
            expected,
            algorithm,
        };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var path = parse.GetValue(input)!;
            var expectedDigest = parse.GetValue(expected)!.Trim();
            if (!Checksum.IsHexDigest(expectedDigest))
            {
                throw new UsageException($"'{expectedDigest}' is not a hex digest.");
            }

            ChecksumAlgorithm kind;
            if (parse.GetValue(algorithm) is { } name)
            {
                kind = ParseOrDefault(name, ChecksumAlgorithm.Sha256);
            }
            else if (!Checksum.TryInferAlgorithm(expectedDigest, out kind))
            {
                throw new UsageException(
                    $"cannot tell the algorithm from a {expectedDigest.Length}-character digest; pass --algorithm.");
            }

            WarnIfWeak(console, kind);
            var actual = await ComputeAsync(path, kind, console, ct);
            if (Checksum.DigestsEqual(expectedDigest, actual))
            {
                console.Out.WriteLine($"OK: {path} matches ({Checksum.DisplayName(kind)})");
                return ExitCodes.Success;
            }

            console.Error.WriteLine($"MISMATCH: {path} ({Checksum.DisplayName(kind)})");
            console.Error.WriteLine($"  expected: {expectedDigest.ToLowerInvariant()}");
            console.Error.WriteLine($"  actual:   {actual}");
            return ExitCodes.Failure;
        });
        return command;
    }

    private static Command Compare(CliConsole console)
    {
        var first = new Argument<string>("first") { Description = "First file" };
        var second = new Argument<string>("second") { Description = "Second file" };
        var algorithm = Algorithm("default: sha256");
        var command = new Command("compare", "Compare two files by digest (exit code 1 if they differ)") { first, second, algorithm };
        CliAction.Set(command, console, async (parse, ct) =>
        {
            var kind = ParseOrDefault(parse.GetValue(algorithm), ChecksumAlgorithm.Sha256);
            WarnIfWeak(console, kind);
            var firstPath = parse.GetValue(first)!;
            var secondPath = parse.GetValue(second)!;
            var firstDigest = await ComputeAsync(firstPath, kind, console, ct);
            var secondDigest = await ComputeAsync(secondPath, kind, console, ct);
            var identical = Checksum.DigestsEqual(firstDigest, secondDigest);

            console.Out.WriteLine(identical ? "identical" : "different");
            console.Out.WriteLine($"  {firstDigest}  {firstPath}");
            console.Out.WriteLine($"  {secondDigest}  {secondPath}");
            return identical ? ExitCodes.Success : ExitCodes.Failure;
        });
        return command;
    }

    private static async Task<string> ComputeAsync(
        string? path, ChecksumAlgorithm algorithm, CliConsole console, CancellationToken cancellationToken)
    {
        await using var stream = CliIO.OpenInput(path, console);
        return await Checksum.ComputeAsync(stream, algorithm, cancellationToken);
    }

    private static ChecksumAlgorithm ParseOrDefault(string? name, ChecksumAlgorithm fallback) =>
        Checksum.TryParseAlgorithm(name, out var algorithm) ? algorithm : fallback;

    private static void WarnIfWeak(CliConsole console, ChecksumAlgorithm algorithm)
    {
        if (Checksum.IsWeak(algorithm))
        {
            console.Error.WriteLine(
                $"warning: {Checksum.DisplayName(algorithm)} is not collision-resistant; use it only to detect accidental corruption.");
        }
    }
}
