namespace DevKit.Cli;

/// <summary>
/// Replaces files atomically: new content goes to a temporary file in the same directory, which is then renamed over
/// the destination. An interrupted run (Ctrl+C, a crash, a full disk) leaves the old file or the new one, never a
/// truncated mix. A symbolic link is written through to its target, a read-only file is refused as it would be by a
/// normal write, and on Linux and macOS the file keeps its permission bits, which the temporary file has from the start.
/// </summary>
internal static class AtomicFile
{
    /// <summary>
    /// Resolves the file that a write to <paramref name="path"/> should replace: the final target of a symbolic link,
    /// otherwise the full path. Throws if the file exists but cannot be written.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The file exists and is read-only to the current user.</exception>
    public static string PrepareTarget(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return fullPath;
        }

        var target = File.ResolveLinkTarget(fullPath, returnFinalTarget: true)?.FullName ?? fullPath;

        // Renaming over a file only needs write access to the directory, so check the file itself. Opening it for
        // writing without truncating fails exactly when an in-place write would.
        using (new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
        }

        return target;
    }

    /// <summary>Gets a unique, hidden temporary path in the same directory as <paramref name="target"/>.</summary>
    public static string CreateTempPath(string target) =>
        Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");

    /// <summary>
    /// Creates the temporary file at <paramref name="tempPath"/> for new content of <paramref name="target"/>. On Linux
    /// and macOS it is created with the mode of the file it will replace (the umask still applies), so content for a
    /// file that only its owner may read, such as secrets that <c>config substitute</c> writes into a 0600 file, is
    /// never readable by other users, not even before <see cref="MoveIntoPlace"/> or when the run is killed.
    /// </summary>
    public static FileStream CreateTempFile(string target, string tempPath, int bufferSize)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = bufferSize,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows() && File.Exists(target))
        {
            options.UnixCreateMode = File.GetUnixFileMode(target);
        }

        return new FileStream(tempPath, options);
    }

    /// <summary>Renames <paramref name="tempPath"/> over <paramref name="target"/>, keeping an existing file's mode.</summary>
    public static void MoveIntoPlace(string tempPath, string target)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(target))
        {
            File.SetUnixFileMode(tempPath, File.GetUnixFileMode(target));
        }

        File.Move(tempPath, target, overwrite: true);
    }

    /// <summary>Replaces the content of <paramref name="path"/> with <paramref name="bytes"/> atomically.</summary>
    public static async Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var target = PrepareTarget(path);
        var tempPath = CreateTempPath(target);
        try
        {
            await using (var stream = CreateTempFile(target, tempPath, 4096))
            {
                await stream.WriteAsync(bytes, cancellationToken);
            }

            MoveIntoPlace(tempPath, target);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>Deletes a leftover temporary file; a failure to do so must not hide the original error.</summary>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the file is hidden and named *.tmp, so a leftover is harmless.
        }
    }
}
