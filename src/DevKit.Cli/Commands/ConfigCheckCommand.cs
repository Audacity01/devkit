using System.CommandLine;
using DevKit.Core.Config;
using DevKit.Core.Text;

namespace DevKit.Cli.Commands;

/// <summary>
/// <c>devkit config check</c>: checks the files that paths and globs select the way .NET reads them, and reports every
/// problem, by key and position only, for a person or a CI system; exit code 1 when there is any.
/// </summary>
internal static class ConfigCheckCommand
{
    private static readonly Dictionary<string, ConfigReportFormat> s_formats = new(StringComparer.Ordinal)
    {
        ["text"] = ConfigReportFormat.Text,
        ["json"] = ConfigReportFormat.Json,
        ["github"] = ConfigReportFormat.GitHub,
        ["azure-pipelines"] = ConfigReportFormat.AzurePipelines,
    };

    // Full paths compare as the file system does: ignoring case on Windows and macOS.
    private static readonly StringComparer s_pathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static Command Create(CliConsole console)
    {
        var patterns = new Argument<string[]>("patterns")
        {
            Description = "Files to check: paths, or globs such as '**/appsettings*.json' (quote globs so that the shell leaves them "
                + "alone). * and ? match within a name, ** matches any number of directories, and case is ignored",
            Arity = ArgumentArity.OneOrMore,
        };
        var gitIgnore = new Option<bool>("--gitignore")
        {
            Description = "Skip files and directories that .gitignore files exclude, as git does; a path without wildcards is always checked",
        };
        var jsonc = Symbols.Jsonc("Read every file as JSONC: allow // and /* */ comments and trailing commas");
        var envLayers = new Option<bool>("--env-layers")
        {
            Description = "Also report keys that an appsettings.{Environment}.json sets but the appsettings.json beside it does not have, "
                + "such as a misspelt override, which leaves the base value in effect. That appsettings.json is checked too",
        };
        var format = new Option<string>("--format")
        {
            HelpName = "format",
            Description = "How to report problems: text, json, github (GitHub Actions annotations) or azure-pipelines "
                + "(Azure Pipelines logging commands)",
            DefaultValueFactory = _ => "text",
        };
        format.AcceptOnlyFromAmong([.. s_formats.Keys]);

        var command = new Command(
            "check",
            "Check JSON config files as .NET reads them: syntax, duplicate keys and, with --env-layers, environment overrides "
            + "(exit code 1 if any problem is found; values are never printed)")
        {
            patterns,
            gitIgnore,
            jsonc,
            envLayers,
            format,
        };
        CliAction.Set(command, console, (parse, ct) => RunAsync(
            new Request(
                console,
                parse.GetValue(patterns)!,
                parse.GetValue(gitIgnore),
                parse.GetValue(jsonc),
                parse.GetValue(envLayers),
                s_formats[parse.GetValue(format)!]),
            ct));
        return command;
    }

    private static async Task<int> RunAsync(Request request, CancellationToken cancellationToken)
    {
        var run = new Run(request);
        var files = FindFiles(run, cancellationToken);
        if (files is null)
        {
            return ExitCodes.IOError; // a pattern matches no file, as reported
        }

        if (request.EnvLayers)
        {
            AddBaseFiles(run, files);
        }

        var results = new Dictionary<string, ConfigFileResult>(s_pathComparer);
        foreach (var file in files)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(file.FullPath, cancellationToken);
                results[file.FullPath] = ConfigChecker.Check(bytes, file.FullPath, request.Jsonc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                run.Error($"{file.DisplayPath}: {ex.Message}");
            }
        }

        var reports = new List<ConfigFileReport>();
        foreach (var file in files.OrderBy(file => file.DisplayPath, StringComparer.Ordinal))
        {
            if (!results.TryGetValue(file.FullPath, out var result))
            {
                continue; // could not be read
            }

            IEnumerable<ConfigProblem> problems = result.Problems;
            if (file.BaseFile is { } baseFile && results.TryGetValue(baseFile, out var baseResult))
            {
                problems = problems
                    .Concat(ConfigChecker.CompareWithBase(result, baseResult, Path.GetFileName(baseFile)))
                    .OrderBy(problem => problem.Line ?? 0)
                    .ThenBy(problem => problem.Column ?? 0);
            }

            reports.Add(new ConfigFileReport(file.DisplayPath, [.. problems]));
        }

        await ConfigReport.WriteAsync(request.Console.StandardOutput, request.Format, reports, cancellationToken);
        return run.HadIOErrors ? ExitCodes.IOError
            : reports.Any(report => report.Problems.Count > 0) ? ExitCodes.Failure
            : ExitCodes.Success;
    }

    /// <summary>
    /// Resolves every pattern to the files it selects, each file once. A pattern that selects nothing is reported, as in
    /// <c>config substitute</c>, and nothing is checked: in CI, it more likely means a wrong path than nothing to check.
    /// </summary>
    /// <returns>The files, or <see langword="null"/> when a pattern matches no file.</returns>
    private static List<CheckedFile>? FindFiles(Run run, CancellationToken cancellationToken)
    {
        var files = new List<CheckedFile>();
        var seen = new HashSet<string>(s_pathComparer);
        var allMatched = true;
        foreach (var pattern in run.Request.Patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                throw new UsageException("a file pattern cannot be empty.");
            }

            var isGlob = PathGlob.IsGlob(pattern);
            var matches = isGlob ? Walk(run, PathGlob.Parse(pattern, ignoreCase: true), cancellationToken) : PlainPath(run, pattern);
            var found = false;
            foreach (var file in matches)
            {
                found = true;
                if (seen.Add(file))
                {
                    files.Add(new CheckedFile(file, run.DisplayPath(file)));
                }
            }

            if (!found)
            {
                run.Error(isGlob ? $"No file matches '{pattern}'." : $"No such file: '{pattern}'.");
                allMatched = false;
            }
        }

        return allMatched ? files : null;
    }

    private static IEnumerable<string> PlainPath(Run run, string pattern)
    {
        // '\' separates directories on every operating system, as in globs.
        var relative = pattern.Replace('\\', '/');
        var path = Path.GetFullPath(Path.Combine(run.Request.Console.WorkingDirectory, relative));
        if (Directory.Exists(path))
        {
            throw new UsageException(
                $"'{pattern}' is a directory; to check the files in it, use a glob such as '{relative.TrimEnd('/')}/**/appsettings*.json'.");
        }

        return File.Exists(path) ? [path] : [];
    }

    /// <summary>
    /// Finds the files below the glob's base directory that it matches. Letters match regardless of case on every
    /// operating system, as in <c>replace --include</c>, so a check finds the same files on every CI runner.
    /// </summary>
    private static IEnumerable<string> Walk(Run run, PathGlob glob, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(Path.Combine(run.Request.Console.WorkingDirectory, glob.BaseDirectory));
        if (!Directory.Exists(root))
        {
            return [];
        }

        var gitIgnore = run.Request.GitIgnore ? GitIgnoreFiles.Open(root) : null;
        return FileWalk.EnumerateFiles(root, ShouldEnter, glob.IsMatch, gitIgnore, ReportUnreadableGitIgnore, cancellationToken);

        // Like replace, never search version-control or build-output directories below the base directory.
        bool ShouldEnter(string directory) =>
            !GlobFilter.AlwaysExcludedDirectories.Contains(directory[(directory.LastIndexOf('/') + 1)..]) && glob.CanMatchBelow(directory);

        void ReportUnreadableGitIgnore(string directory, Exception ex)
        {
            var shown = run.DisplayPath(Path.Combine(root, directory));
            run.Error($"cannot read {run.DisplayPath(Path.Combine(root, directory, GitIgnoreMatcher.FileName))}, so {shown} was skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// For <c>--env-layers</c>: links every <c>appsettings.{Environment}.json</c> to the <c>appsettings.json</c> in its
    /// directory, and adds that file to the ones to check if no pattern selected it.
    /// </summary>
    private static void AddBaseFiles(Run run, List<CheckedFile> files)
    {
        var known = files.ToDictionary(file => file.FullPath, s_pathComparer);
        foreach (var file in files.ToList())
        {
            if (!ConfigChecker.IsEnvironmentFileName(file.FullPath))
            {
                continue;
            }

            var baseFile = FindBaseFile(Path.GetDirectoryName(file.FullPath)!);
            if (baseFile is null)
            {
                run.Note($"{file.DisplayPath}: no {ConfigChecker.BaseFileName} in the same directory, so --env-layers compared nothing.");
                continue;
            }

            file.BaseFile = baseFile;
            if (!known.ContainsKey(baseFile))
            {
                var added = new CheckedFile(baseFile, run.DisplayPath(baseFile));
                known.Add(baseFile, added);
                files.Add(added);
            }
        }
    }

    /// <summary>Finds <c>appsettings.json</c> in a directory, in any case if there is no file with exactly that name.</summary>
    private static string? FindBaseFile(string directory)
    {
        var candidates = Directory
            .EnumerateFiles(directory, ConfigChecker.BaseFileName, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .Order(StringComparer.Ordinal)
            .ToList();
        return candidates.Find(path => Path.GetFileName(path) == ConfigChecker.BaseFileName) ?? candidates.FirstOrDefault();
    }

    private sealed record Request(
        CliConsole Console,
        string[] Patterns,
        bool GitIgnore,
        bool Jsonc,
        bool EnvLayers,
        ConfigReportFormat Format);

    /// <summary>A file to check: its full path, the path to show, and for an environment's file, its base file.</summary>
    private sealed class CheckedFile(string fullPath, string displayPath)
    {
        public string FullPath { get; } = fullPath;

        public string DisplayPath { get; } = displayPath;

        public string? BaseFile { get; set; }
    }

    /// <summary>The state of one run: where it runs, and whether a file could not be read.</summary>
    private sealed class Run(Request request)
    {
        public Request Request { get; } = request;

        public bool HadIOErrors { get; private set; }

        /// <summary>Gets the path to show for a file: relative to the current directory, with <c>/</c> separators.</summary>
        public string DisplayPath(string fullPath) => FileWalk.RelativePath(Request.Console.WorkingDirectory, fullPath);

        public void Error(string message)
        {
            Request.Console.Error.WriteLine($"error: {message}");
            HadIOErrors = true;
        }

        public void Note(string message) => Request.Console.Error.WriteLine($"note: {message}");
    }
}
