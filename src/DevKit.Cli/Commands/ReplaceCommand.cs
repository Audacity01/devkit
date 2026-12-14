using System.CommandLine;
using System.Globalization;
using System.Text.RegularExpressions;
using DevKit.Core.Text;

namespace DevKit.Cli.Commands;

/// <summary>
/// <c>devkit replace</c>: find and replace in standard input, one file or a directory tree. Files are only listed
/// unless <c>--apply</c> is given; version-control, build-output and binary files are skipped, and with
/// <c>--gitignore</c> so is everything that <c>.gitignore</c> files exclude; each file keeps its encoding, byte-order
/// mark and line endings, and is replaced atomically.
/// </summary>
internal static class ReplaceCommand
{
    /// <summary>Files larger than this are skipped in directory mode.</summary>
    internal const long MaxFileBytes = 32L * 1024 * 1024;

    private const int MaxLineLength = 200;

    public static Command Create(CliConsole console)
    {
        var find = new Argument<string>("find") { Description = "Text to find, or a .NET regular expression with --regex" };
        var replacement = new Argument<string>("replacement")
        {
            Description = "Replacement text; with --regex, $1 and ${name} insert captured groups",
        };
        var path = new Argument<string?>("path")
        {
            Description = "File or directory; omit or use - to filter standard input to standard output",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var regex = new Option<bool>("--regex", "-r")
        {
            Description = "Treat <find> as a regular expression (^ and $ match at line breaks; 5-second timeout)",
        };
        var ignoreCase = new Option<bool>("--ignore-case", "-i") { Description = "Match without regard to case" };
        var include = new Option<string[]>("--include")
        {
            HelpName = "glob",
            Description = "In a directory, only touch files matching this glob, e.g. '*.cs' or 'src/**/*.json' (repeatable)",
        };
        var exclude = new Option<string[]>("--exclude")
        {
            HelpName = "glob",
            Description = "In a directory, skip files or directories matching this glob (repeatable)",
        };
        var gitIgnore = new Option<bool>("--gitignore")
        {
            Description = "In a directory, also skip files and directories that .gitignore files exclude, as git does",
        };
        var apply = new Option<bool>("--apply") { Description = "Write the changes; without it, matches are only listed" };
        var output = new Option<string?>("--output", "-o")
        {
            HelpName = "file",
            Description = "For standard input or a single file: write the result to this file, leaving the input unchanged",
        };

        var command = new Command(
            "replace",
            "Find and replace text in standard input, a file or a directory tree (a dry run unless --apply is given)")
        {
            find,
            replacement,
            path,
            regex,
            ignoreCase,
            include,
            exclude,
            gitIgnore,
            apply,
            output,
        };

        CliAction.Set(command, console, (parse, ct) =>
        {
            var replacer = new TextReplacer(new ReplaceOptions
            {
                Find = parse.GetValue(find)!,
                Replacement = parse.GetValue(replacement)!,
                UseRegex = parse.GetValue(regex),
                IgnoreCase = parse.GetValue(ignoreCase),
            });
            var request = new Request(
                console,
                replacer,
                parse.GetValue(path),
                parse.GetValue(include) ?? [],
                parse.GetValue(exclude) ?? [],
                parse.GetValue(gitIgnore),
                parse.GetValue(apply),
                parse.GetValue(output));
            return RunAsync(request, ct);
        });
        return command;
    }

    private static Task<int> RunAsync(Request request, CancellationToken cancellationToken)
    {
        var target = request.Path;
        var hasDirectoryOptions = request.Include.Length > 0 || request.Exclude.Length > 0 || request.GitIgnore;
        if (!CliIO.IsStdio(target) && Directory.Exists(target))
        {
            if (request.Output is not null)
            {
                throw new UsageException("--output works with standard input or a single file, not a directory.");
            }

            return ReplaceInDirectoryAsync(request, target!, cancellationToken);
        }

        if (hasDirectoryOptions)
        {
            throw new UsageException("--include, --exclude and --gitignore apply only when the path is a directory.");
        }

        if (request.Apply && request.Output is not null)
        {
            throw new UsageException("use either --apply (change the file) or --output (write elsewhere), not both.");
        }

        if (CliIO.IsStdio(target))
        {
            if (request.Apply)
            {
                throw new UsageException("--apply needs a file or directory; standard input always goes to standard output.");
            }

            return FilterAsync(request, target, cancellationToken);
        }

        return File.Exists(target)
            ? ReplaceInFileAsync(request, target!, cancellationToken)
            : throw new FileNotFoundException($"No such file or directory: '{target}'.", target);
    }

    private static async Task<int> FilterAsync(Request request, string? path, CancellationToken cancellationToken)
    {
        byte[] bytes;
        await using (var input = CliIO.OpenInput(path, request.Console))
        {
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken);
            bytes = buffer.ToArray();
        }

        var decoded = Decode(bytes, "standard input");
        var result = Replace(request.Replacer, decoded.Text, "standard input");
        await using var output = OutputTarget.Open(request.Output, request.Console);
        await output.Stream.WriteAsync(decoded.Encode(result.Text), cancellationToken);
        await output.CommitAsync(cancellationToken);
        return ExitCodes.Success;
    }

    private static async Task<int> ReplaceInFileAsync(Request request, string path, CancellationToken cancellationToken)
    {
        var decoded = Decode(await File.ReadAllBytesAsync(path, cancellationToken), path);
        var result = Replace(request.Replacer, decoded.Text, path);
        var console = request.Console;

        if (request.Output is not null)
        {
            await using var output = OutputTarget.Open(request.Output, console);
            await output.Stream.WriteAsync(decoded.Encode(result.Text), cancellationToken);
            await output.CommitAsync(cancellationToken);
            console.Out.WriteLine($"{Count(result.Count, "match", "matches")} replaced; result written to {request.Output}.");
            return ExitCodes.Success;
        }

        if (result.Count > 0)
        {
            WriteMatches(console.Out, path, result);
            if (request.Apply)
            {
                await WriteIfChangedAsync(path, decoded, result, cancellationToken);
            }
        }

        WriteSummary(console.Out, result.Count, result.Count > 0 ? 1 : 0, request.Apply);
        return ExitCodes.Success;
    }

    private static async Task<int> ReplaceInDirectoryAsync(Request request, string directory, CancellationToken cancellationToken)
    {
        var console = request.Console;
        var root = Path.GetFullPath(directory);
        var filter = new GlobFilter(request.Include, request.Exclude);
        var gitIgnore = request.GitIgnore ? GitIgnoreFiles.Open(root) : null;
        long matches = 0;
        var files = 0;
        var binaryFiles = 0;
        var ioErrors = false;

        foreach (var file in EnumerateFiles(root, filter, gitIgnore, ReportUnreadableGitIgnore, cancellationToken))
        {
            var relative = RelativePath(root, file);
            try
            {
                if (new FileInfo(file).Length > MaxFileBytes)
                {
                    console.Error.WriteLine($"skipped {relative}: larger than {MaxFileBytes / (1024 * 1024)} MB");
                    continue;
                }

                var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
                if (!TextFileCodec.TryDecode(bytes, out var decoded, out var reason))
                {
                    if (reason == "binary file")
                    {
                        binaryFiles++;
                    }
                    else
                    {
                        console.Error.WriteLine($"skipped {relative}: {reason}");
                    }

                    continue;
                }

                var result = Replace(request.Replacer, decoded.Text, relative);
                if (result.Count == 0)
                {
                    continue;
                }

                files++;
                matches += result.Count;
                WriteMatches(console.Out, relative, result);
                if (request.Apply)
                {
                    await WriteIfChangedAsync(file, decoded, result, cancellationToken);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                console.Error.WriteLine($"error: {relative}: {ex.Message}");
                ioErrors = true;
            }
        }

        WriteSummary(console.Out, matches, files, request.Apply);
        if (binaryFiles > 0)
        {
            console.Out.WriteLine($"Skipped {Count(binaryFiles, "binary file", "binary files")}.");
        }

        return ioErrors ? ExitCodes.IOError : ExitCodes.Success;

        void ReportUnreadableGitIgnore(string directory, Exception ex)
        {
            var file = directory == "." ? GitIgnoreMatcher.FileName : $"{directory}/{GitIgnoreMatcher.FileName}";
            console.Error.WriteLine($"error: cannot read {file}, so {directory} was skipped: {ex.Message}");
            ioErrors = true;
        }
    }

    /// <summary>
    /// Walks the tree depth-first in ordinal order, pruning excluded and git-ignored directories and not following
    /// links. A directory whose <c>.gitignore</c> cannot be read is reported and skipped, since its rules are unknown.
    /// </summary>
    private static IEnumerable<string> EnumerateFiles(
        string root,
        GlobFilter filter,
        GitIgnoreFiles? gitIgnore,
        Action<string, Exception> onUnreadableGitIgnore,
        CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
        };
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            if (gitIgnore is not null)
            {
                try
                {
                    gitIgnore.AddDirectory(directory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    onUnreadableGitIgnore(RelativePath(root, directory), ex);
                    continue;
                }
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*", options).Order(StringComparer.Ordinal))
            {
                var relative = RelativePath(root, file);
                if (filter.IsMatch(relative) && (gitIgnore is null || !gitIgnore.IsIgnored(relative, isDirectory: false)))
                {
                    yield return file;
                }
            }

            foreach (var child in Directory.EnumerateDirectories(directory, "*", options).OrderDescending(StringComparer.Ordinal))
            {
                var relative = RelativePath(root, child);
                if (filter.ShouldEnterDirectory(relative) && (gitIgnore is null || !gitIgnore.IsIgnored(relative, isDirectory: true)))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static DecodedText Decode(byte[] bytes, string source) =>
        TextFileCodec.TryDecode(bytes, out var decoded, out var reason)
            ? decoded
            : throw new InvalidDataException($"{source} was not changed: {reason}.");

    private static ReplaceResult Replace(TextReplacer replacer, string text, string source)
    {
        try
        {
            return replacer.Replace(text);
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw new InvalidDataException(
                $"the regular expression timed out after {ex.MatchTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s on {source}; simplify the pattern.",
                ex);
        }
    }

    private static async Task WriteIfChangedAsync(
        string path, DecodedText decoded, ReplaceResult result, CancellationToken cancellationToken)
    {
        if (!string.Equals(result.Text, decoded.Text, StringComparison.Ordinal))
        {
            await AtomicFile.WriteAllBytesAsync(path, decoded.Encode(result.Text), cancellationToken);
        }
    }

    private static void WriteMatches(TextWriter output, string displayPath, ReplaceResult result)
    {
        output.WriteLine(displayPath);
        foreach (var line in result.GetMatchedLines())
        {
            var text = line.Text.Length > MaxLineLength ? string.Concat(line.Text.AsSpan(0, MaxLineLength), "...") : line.Text;
            output.WriteLine($"  {line.Number}: {text}");
        }
    }

    private static void WriteSummary(TextWriter output, long matches, int files, bool applied)
    {
        var counts = $"{Count(matches, "match", "matches")} in {Count(files, "file", "files")}";
        output.WriteLine(applied
            ? $"Replaced {counts}."
            : matches == 0
                ? "No matches."
                : $"Found {counts}. Dry run: nothing was written; add --apply to make the changes.");
    }

    private static string Count(long count, string singular, string plural) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? singular : plural)}";

    private static string RelativePath(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private sealed record Request(
        CliConsole Console,
        TextReplacer Replacer,
        string? Path,
        string[] Include,
        string[] Exclude,
        bool GitIgnore,
        bool Apply,
        string? Output);
}
