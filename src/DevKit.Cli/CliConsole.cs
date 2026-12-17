using System.Text;

namespace DevKit.Cli;

/// <summary>
/// The standard streams a command reads and writes, the clock it reads and its view of the environment. Commands
/// never touch <see cref="Console"/>, the system clock or environment variables directly, so tests can run the whole
/// CLI in-process with in-memory streams, a fixed time and a made-up environment.
/// </summary>
internal sealed class CliConsole
{
    /// <summary>UTF-8 without a byte-order mark: what every text output of the tool uses.</summary>
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Gets a function that opens standard input as a byte stream.</summary>
    public required Func<Stream> OpenStandardInput { get; init; }

    /// <summary>Gets standard output as a byte stream, for binary and streamed output.</summary>
    public required Stream StandardOutput { get; init; }

    /// <summary>Gets a UTF-8 writer over <see cref="StandardOutput"/> that flushes after every write.</summary>
    public required TextWriter Out { get; init; }

    /// <summary>Gets the writer for diagnostics and errors.</summary>
    public required TextWriter Error { get; init; }

    /// <summary>Gets a value indicating whether standard input is piped or redirected rather than a terminal.</summary>
    public required bool IsInputRedirected { get; init; }

    /// <summary>
    /// Gets the clock for commands that read the time (<c>jwt decode</c>, <c>time</c> and <c>uuid --version 7</c>);
    /// <c>time</c> also takes the local time zone from it.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Gets a function that returns an environment variable's value, or <see langword="null"/> when it is not set.
    /// <c>hash hmac --key-env</c> reads the variable the user names this way.
    /// </summary>
    public Func<string, string?> GetEnvironmentVariable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>
    /// Gets a function that returns every environment variable, by name. Only <c>config substitute</c> reads them all,
    /// to match their names with keys in config files; it never prints a value.
    /// </summary>
    public Func<IReadOnlyDictionary<string, string>> GetEnvironmentVariables { get; init; } = ReadEnvironmentVariables;

    /// <summary>
    /// Gets the directory that relative paths and globs in <c>config check</c> and <c>config substitute</c> start from,
    /// and that the paths they report are relative to: the current directory, or a temporary directory in tests.
    /// </summary>
    public string WorkingDirectory { get; init; } = Environment.CurrentDirectory;

    /// <summary>Creates a console bound to the process's real standard streams.</summary>
    public static CliConsole FromProcess()
    {
        var useWindowsConsole = OperatingSystem.IsWindows() && !(Console.IsOutputRedirected && Console.IsErrorRedirected);
        if (useWindowsConsole)
        {
            // A Windows console shows the bytes it receives in its own code page (often 437), so UTF-8 output would
            // turn "é" into "├⌐". With a UTF-16 OutputEncoding, .NET writes to the console with WriteConsoleW, which
            // shows every character whatever the code page, and the console's code page is left unchanged.
            Console.OutputEncoding = Encoding.Unicode;
        }

        var stdout = ToConsole(Console.OpenStandardOutput(), useWindowsConsole && !Console.IsOutputRedirected);
        var stderr = ToConsole(Console.OpenStandardError(), useWindowsConsole && !Console.IsErrorRedirected);
        return new CliConsole
        {
            OpenStandardInput = Console.OpenStandardInput,
            StandardOutput = stdout,
            Out = new StreamWriter(stdout, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" },
            Error = new StreamWriter(stderr, Utf8NoBom) { AutoFlush = true, NewLine = "\n" },
            IsInputRedirected = Console.IsInputRedirected,
        };
    }

    private static Dictionary<string, string> ReadEnvironmentVariables()
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            variables[(string)entry.Key] = (string?)entry.Value ?? string.Empty;
        }

        return variables;
    }

    /// <summary>Converts the tool's UTF-8 output to the UTF-16 that a Windows console stream expects.</summary>
    private static Stream ToConsole(Stream stream, bool isWindowsConsole) => isWindowsConsole
        ? Encoding.CreateTranscodingStream(stream, new UnicodeEncoding(bigEndian: false, byteOrderMark: false), Encoding.UTF8)
        : stream;
}
