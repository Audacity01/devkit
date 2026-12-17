using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using DevKit.Core.Config;
using DevKit.Core.Json;
using DevKit.Core.Text;

namespace DevKit.Cli.Commands;

/// <summary>
/// <c>devkit config substitute</c>: sets the values of existing keys in JSON and JSONC files from environment variables
/// named after them, with the rules of the archived <c>microsoft/variable-substitution</c> GitHub Action (see
/// <see cref="JsonSubstitution"/>). Every file is read and substituted in memory before any is written, so an invalid
/// or unsupported file stops the run with no file changed. Values never appear in the output, not even in errors.
/// </summary>
internal static class ConfigSubstituteCommand
{
    /// <summary>The issue that tracks XML support (Web.config and app.config files).</summary>
    internal const string XmlIssueUrl = "https://github.com/Audacity01/devkit/issues/16";

    /// <summary>The issue that tracks YAML support.</summary>
    internal const string YamlIssueUrl = "https://github.com/Audacity01/devkit/issues/17";

    // Globs ignore case where the file system usually does: on Windows and macOS.
    private static readonly bool s_ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private static readonly StringComparer s_pathComparer = s_ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // Hidden files and directories are searched too; links to directories are not followed.
    private static readonly EnumerationOptions s_fileOptions = new() { AttributesToSkip = 0, IgnoreInaccessible = true };

    private static readonly EnumerationOptions s_directoryOptions = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
    };

    public static Command Create(CliConsole console)
    {
        var files = new Option<string[]>("--files")
        {
            HelpName = "globs",
            Description = "Files to substitute into: paths or globs separated by commas or new lines, such as "
                + "'appsettings.json,config/**/*.json', relative to the current directory (repeatable)",
            Required = true,
        };
        var dryRun = new Option<bool>("--dry-run") { Description = "List the keys that would be substituted, and change no file" };
        var command = new Command(
            "substitute",
            "Set existing keys in JSON files from environment variables named after them, such as ConnectionStrings__Default "
            + "or Logging.LogLevel.Default (no key is added, and values are never printed)")
        {
            files,
            dryRun,
        };
        CliAction.Set(command, console, (parse, ct) => RunAsync(console, parse.GetValue(files) ?? [], parse.GetValue(dryRun), ct));
        return command;
    }

    private static async Task<int> RunAsync(CliConsole console, string[] fileArguments, bool dryRun, CancellationToken cancellationToken)
    {
        var patterns = fileArguments
            .SelectMany(argument => argument.Split([',', '\n']))
            .Select(pattern => pattern.Trim())
            .Where(pattern => pattern.Length > 0)
            .ToList();
        if (patterns.Count == 0)
        {
            throw new UsageException("--files names no file: give paths or globs separated by commas, such as --files appsettings.json.");
        }

        var files = FindFiles(console.WorkingDirectory, patterns, cancellationToken);
        var variables = SubstitutionVariables.Create(console.GetEnvironmentVariables());

        // Read and substitute every file before writing any.
        var plans = new List<FilePlan>(files.Count);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            plans.Add(await PlanAsync(file, variables, cancellationToken));
        }

        WriteKeys(console.Out, plans);
        var keys = plans.Sum(plan => plan.Result.Keys.Count);
        var matchedFiles = plans.Count(plan => plan.Result.Keys.Count > 0);
        if (keys == 0)
        {
            console.Error.WriteLine(
                "error: no key in these files matches an environment variable, so nothing was substituted. Variable names "
                + "match keys case-sensitively, with '.', '__' or ':' between levels, such as ConnectionStrings__Default.");
            return ExitCodes.Failure;
        }

        var counts = $"{Count(keys, "key", "keys")} in {FileCount(matchedFiles, plans.Count)}";
        if (dryRun)
        {
            console.Out.WriteLine($"Dry run: {counts} would be substituted; no file was changed.");
            return ExitCodes.Success;
        }

        var changed = plans.Where(plan => plan.Result.IsChanged).ToList();
        foreach (var plan in changed)
        {
            // Fails, before anything is written, if a file is read-only.
            AtomicFile.PrepareTarget(plan.File.FullPath);
        }

        foreach (var plan in changed)
        {
            await AtomicFile.WriteAllBytesAsync(plan.File.FullPath, plan.Decoded.Encode(plan.Result.Text), cancellationToken);
        }

        console.Out.WriteLine($"Substituted {counts}.");
        return ExitCodes.Success;
    }

    /// <summary>
    /// Resolves the patterns to files, in the order given; a file that several patterns select is listed once. A path
    /// that does not exist, or a glob that selects nothing, fails the run.
    /// </summary>
    private static List<ConfigFile> FindFiles(string workingDirectory, List<string> patterns, CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(s_pathComparer);
        var files = new List<ConfigFile>();
        foreach (var pattern in patterns)
        {
            List<string> matches;
            if (PathGlob.IsGlob(pattern))
            {
                var glob = PathGlob.Parse(pattern, s_ignoreCase);
                var baseDirectory = Path.GetFullPath(Path.Combine(workingDirectory, glob.BaseDirectory));
                matches = [.. Walk(baseDirectory, glob, cancellationToken)];
                if (matches.Count == 0)
                {
                    throw new FileNotFoundException($"No file matches '{pattern}'.");
                }
            }
            else
            {
                // '\' separates directories on every operating system, as in globs.
                var path = Path.GetFullPath(Path.Combine(workingDirectory, pattern.Replace('\\', '/')));
                if (Directory.Exists(path))
                {
                    throw new UsageException(
                        $"'{pattern}' is a directory: name the files, or use a glob such as '{pattern.TrimEnd('/', '\\')}/*.json'.");
                }

                matches = File.Exists(path) ? [path] : throw new FileNotFoundException($"No such file: '{pattern}'.", pattern);
            }

            foreach (var match in matches.Where(seen.Add))
            {
                files.Add(new ConfigFile(match, DisplayPath(workingDirectory, match)));
            }
        }

        return files;
    }

    /// <summary>
    /// Finds the files below <paramref name="baseDirectory"/> that <paramref name="glob"/> matches, depth-first in ordinal
    /// order, no deeper than the glob can match. <c>.git</c> directories are skipped and links to directories are not
    /// followed.
    /// </summary>
    private static IEnumerable<string> Walk(string baseDirectory, PathGlob glob, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(baseDirectory))
        {
            yield break;
        }

        var pending = new Stack<(string Directory, int Depth)>();
        pending.Push((baseDirectory, 0));
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, depth) = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(directory, "*", s_fileOptions).Order(StringComparer.Ordinal))
            {
                if (glob.IsMatch(Path.GetRelativePath(baseDirectory, file)))
                {
                    yield return file;
                }
            }

            if (glob.MaxDepth is { } maxDepth && depth >= maxDepth)
            {
                continue;
            }

            foreach (var child in Directory.EnumerateDirectories(directory, "*", s_directoryOptions).OrderDescending(StringComparer.Ordinal))
            {
                if (!Path.GetFileName(child).Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    pending.Push((child, depth + 1));
                }
            }
        }
    }

    /// <summary>Reads a file and substitutes into it in memory; nothing is written here.</summary>
    private static async Task<FilePlan> PlanAsync(ConfigFile file, SubstitutionVariables variables, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(file.FullPath, cancellationToken);
        if (!TextFileCodec.TryDecode(bytes, out var decoded, out var reason))
        {
            throw new InvalidDataException($"{file.DisplayPath}: cannot read it as text ({reason}). No file was changed.");
        }

        try
        {
            return new FilePlan(file, decoded, JsonSubstitution.Substitute(decoded.Text, variables));
        }
        catch (JsonException ex)
        {
            var format = JsonSubstitution.GuessOtherFormat(file.FullPath, decoded.Text);
            if (format is not null)
            {
                var issue = format == "YAML" ? YamlIssueUrl : XmlIssueUrl;
                throw new UsageException(
                    $"{file.DisplayPath}: {format} files are not supported yet, only JSON and JSONC, so no file was changed. "
                    + $"Support for {format} is tracked in {issue}; add a +1 there if you need it.");
            }

            var description = JsonValidationResult.FromException(ex, JsonSyntax.Jsonc).Describe();
            throw new InvalidDataException($"{file.DisplayPath}: {description} No file was changed.", ex);
        }
        catch (ConfigSubstitutionException ex)
        {
            throw new InvalidDataException($"{file.DisplayPath}: {ex.Message} No file was changed.", ex);
        }
    }

    /// <summary>Lists each file and the keys substituted in it, by name: never a value.</summary>
    private static void WriteKeys(TextWriter output, List<FilePlan> plans)
    {
        foreach (var plan in plans)
        {
            output.WriteLine(plan.File.DisplayPath);
            if (plan.Result.Keys.Count == 0)
            {
                output.WriteLine("  no key matches a variable");
            }

            foreach (var key in plan.Result.Keys)
            {
                output.WriteLine(string.Equals(key.Key, key.Variable, StringComparison.Ordinal)
                    ? $"  {key.Key}"
                    : $"  {key.Key} (from {key.Variable})");
            }
        }
    }

    /// <summary>A path relative to the working directory, with <c>/</c> separators; the full path for a file outside it.</summary>
    private static string DisplayPath(string workingDirectory, string fullPath)
    {
        var relative = Path.GetRelativePath(workingDirectory, fullPath);
        var outside = Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return (outside ? fullPath : relative).Replace('\\', '/');
    }

    private static string FileCount(int matched, int total) =>
        matched == total ? Count(total, "file", "files") : $"{matched.ToString(CultureInfo.InvariantCulture)} of {Count(total, "file", "files")}";

    private static string Count(int count, string singular, string plural) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? singular : plural)}";

    private sealed record ConfigFile(string FullPath, string DisplayPath);

    private sealed record FilePlan(ConfigFile File, DecodedText Decoded, JsonSubstitutionResult Result);
}
