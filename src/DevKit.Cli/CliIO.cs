using System.Text;

namespace DevKit.Cli;

/// <summary>The command line is valid syntax but asks for something that cannot be done.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>Resolves the input and output conventions every command shares.</summary>
internal static class CliIO
{
    /// <summary>The path that means "standard input" or "standard output".</summary>
    public const string StdioPath = "-";

    private const int BufferSize = 81920;

    // Reading only. With a preamble, StreamReader skips a UTF-8 BOM itself and keeps this strict decoder; without
    // one, it would switch to the lenient Encoding.UTF8 when it detects the BOM.
    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Gets the paths to read: the given ones, or standard input when there are none.</summary>
    public static IReadOnlyList<string?> PathsOrStdin(string[]? paths)
    {
        if (paths is { Length: > 0 })
        {
            return paths;
        }

        return [null];
    }

    /// <summary>Gets whether a path argument means standard input or output.</summary>
    public static bool IsStdio(string? path) => path is null or StdioPath;

    /// <summary>
    /// Opens a file, or standard input when <paramref name="path"/> is <c>-</c> or omitted. Omitting it while
    /// standard input is a terminal is a usage error, so the tool never sits waiting for typed input by surprise.
    /// </summary>
    public static Stream OpenInput(string? path, CliConsole console)
    {
        if (!IsStdio(path))
        {
            return new FileStream(
                path!, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }

        if (path is null && !console.IsInputRedirected)
        {
            throw new UsageException("no input: pass a file path, or pipe data to standard input ('-' reads it explicitly)");
        }

        return console.OpenStandardInput();
    }

    /// <summary>
    /// Opens <paramref name="path"/> (or standard input) as UTF-8 text; a UTF-16 or UTF-32 byte-order mark is
    /// honoured. Bytes that are not valid UTF-8 throw <see cref="DecoderFallbackException"/> instead of being
    /// silently replaced with U+FFFD.
    /// </summary>
    public static StreamReader OpenTextInput(string? path, CliConsole console) =>
        new(OpenInput(path, console), s_strictUtf8, detectEncodingFromByteOrderMarks: true, BufferSize);

    /// <summary>Reads a short value from an argument or, when it is omitted or <c>-</c>, from standard input.</summary>
    /// <remarks>
    /// One trailing line break is removed from piped input, because <c>echo</c> adds one. Omitting the value while
    /// standard input is a terminal is a usage error, as in <see cref="OpenInput"/>.
    /// </remarks>
    public static async Task<string> ReadValueAsync(string? value, CliConsole console, CancellationToken cancellationToken)
    {
        if (!IsStdio(value))
        {
            return value!;
        }

        if (value is null && !console.IsInputRedirected)
        {
            throw new UsageException("no input: pass the value as an argument, or pipe it to standard input ('-' reads it explicitly)");
        }

        using var reader = OpenTextInput(value, console);
        var text = await reader.ReadToEndAsync(cancellationToken);
        return text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2]
            : text.EndsWith('\n') ? text[..^1]
            : text;
    }
}

/// <summary>
/// Where a command writes its result: standard output, or a file. Files are written to a temporary sibling and
/// moved into place on <see cref="CommitAsync"/> (see <see cref="AtomicFile"/>), so a failed run never leaves a
/// half-written file and the output may safely be the same file as the input.
/// </summary>
internal sealed class OutputTarget : IAsyncDisposable
{
    private readonly string? _path;
    private readonly string? _tempPath;
    private bool _committed;

    private OutputTarget(Stream stream, string? path, string? tempPath)
    {
        Stream = stream;
        _path = path;
        _tempPath = tempPath;
    }

    /// <summary>Gets the stream to write the result to.</summary>
    public Stream Stream { get; }

    /// <summary>Opens standard output when <paramref name="path"/> is <c>-</c> or omitted, otherwise a file.</summary>
    public static OutputTarget Open(string? path, CliConsole console)
    {
        if (CliIO.IsStdio(path))
        {
            return new OutputTarget(console.StandardOutput, null, null);
        }

        var target = AtomicFile.PrepareTarget(path!);
        var tempPath = AtomicFile.CreateTempPath(target);
        var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        return new OutputTarget(stream, target, tempPath);
    }

    /// <summary>Creates a UTF-8 text writer over <see cref="Stream"/> that leaves the stream open.</summary>
    public StreamWriter CreateTextWriter() => new(Stream, CliConsole.Utf8NoBom, bufferSize: 81920, leaveOpen: true);

    /// <summary>Flushes the output and, for a file, moves it into place.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await Stream.FlushAsync(cancellationToken);
        if (_tempPath is not null)
        {
            await Stream.DisposeAsync();
            AtomicFile.MoveIntoPlace(_tempPath, _path!);
        }

        _committed = true;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_tempPath is null)
        {
            return;
        }

        await Stream.DisposeAsync();
        if (!_committed)
        {
            AtomicFile.TryDelete(_tempPath);
        }
    }
}
