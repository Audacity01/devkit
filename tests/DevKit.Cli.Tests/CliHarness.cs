using System.Text;

namespace DevKit.Cli.Tests;

/// <summary>The outcome of one in-process run of the CLI.</summary>
internal sealed record CliResult(int ExitCode, byte[] StdoutBytes, string Stderr)
{
    public string Stdout => Encoding.UTF8.GetString(StdoutBytes);
}

/// <summary>Runs <c>devkit</c> in-process against in-memory standard streams.</summary>
internal static class CliHarness
{
    public const int HelpWidth = 120;

    public static Task<CliResult> RunAsync(params string[] args) => RunAsync(args, stdin: null);

    public static Task<CliResult> RunWithInputAsync(string stdin, params string[] args) =>
        RunAsync(args, Encoding.UTF8.GetBytes(stdin));

    /// <summary>Runs <c>devkit</c> as if <paramref name="directory"/> were the current directory.</summary>
    public static Task<CliResult> RunInAsync(string directory, params string[] args) =>
        RunAsync(args, stdin: null, workingDirectory: directory);

    public static async Task<CliResult> RunAsync(
        string[] args,
        byte[]? stdin,
        CancellationToken? cancellationToken = null,
        TimeProvider? timeProvider = null,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null)
    {
        var stdout = new MemoryStream();
        var stderr = new StringWriter { NewLine = "\n" };
        var console = CreateConsole(stdout, stderr, stdin, timeProvider, environment, workingDirectory);

        var exitCode = await DevKitApp.RunAsync(
            args, console, HelpWidth, cancellationToken ?? TestContext.Current.CancellationToken);
        return new CliResult(exitCode, stdout.ToArray(), stderr.ToString());
    }

    /// <summary>
    /// Creates a console over in-memory streams; with no arguments, one that reads nothing, discards output, uses
    /// the system clock, sees no environment variables and starts from the process's current directory, so no test
    /// depends on the real environment.
    /// </summary>
    public static CliConsole CreateConsole(
        MemoryStream? stdout = null,
        TextWriter? stderr = null,
        byte[]? stdin = null,
        TimeProvider? timeProvider = null,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null)
    {
        stdout ??= new MemoryStream();
        return new CliConsole
        {
            OpenStandardInput = () => new MemoryStream(stdin ?? []),
            StandardOutput = stdout,
            Out = new StreamWriter(stdout, CliConsole.Utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" },
            Error = stderr ?? TextWriter.Null,
            IsInputRedirected = stdin is not null,
            TimeProvider = timeProvider ?? TimeProvider.System,
            GetEnvironmentVariable = name => environment?.GetValueOrDefault(name),
            GetEnvironmentVariables = () => environment ?? new Dictionary<string, string>(),
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
    }
}

/// <summary>A clock that always returns the same time, with a fixed local time zone: UTC unless one is given.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset utcNow, TimeZoneInfo? localTimeZone = null) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;

    public override TimeZoneInfo LocalTimeZone => localTimeZone ?? TimeZoneInfo.Utc;
}

/// <summary>A unique directory under the system temp path, deleted on dispose. CLI tests only write in here.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), "devkit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string Write(string relative, string text) => WriteBytes(relative, Encoding.UTF8.GetBytes(text));

    public string WriteBytes(string relative, byte[] bytes)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string Read(string relative) => File.ReadAllText(PathOf(relative));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a virus scanner or indexer may briefly hold a file open on Windows.
        }
    }
}
