namespace DevKit.Cli;

/// <summary>
/// Walks a directory tree for the commands that work on many files (<c>replace</c> and <c>config check</c>): depth-first,
/// in ordinal order, without following symbolic links or junctions, and optionally skipping what <c>.gitignore</c> files
/// exclude.
/// </summary>
internal static class FileWalk
{
    /// <summary>
    /// Enumerates the files below <paramref name="root"/> that <paramref name="includeFile"/> selects, entering only the
    /// directories that <paramref name="enterDirectory"/> accepts and <paramref name="gitIgnore"/> does not ignore. A
    /// directory whose <c>.gitignore</c> cannot be read is passed to <paramref name="onUnreadableGitIgnore"/> and skipped,
    /// since its rules are unknown.
    /// </summary>
    /// <param name="root">The full path of the directory to walk.</param>
    /// <param name="enterDirectory">Whether to enter a directory, given its path relative to the root with <c>/</c> separators.</param>
    /// <param name="includeFile">Whether to return a file, given its path relative to the root with <c>/</c> separators.</param>
    /// <param name="gitIgnore">The <c>.gitignore</c> rules to honour, or <see langword="null"/> to ignore them.</param>
    /// <param name="onUnreadableGitIgnore">Called with the relative directory and the error when a <c>.gitignore</c> cannot be read.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <returns>The full paths of the selected files.</returns>
    public static IEnumerable<string> EnumerateFiles(
        string root,
        Func<string, bool> enterDirectory,
        Func<string, bool> includeFile,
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
                if (includeFile(relative) && (gitIgnore is null || !gitIgnore.IsIgnored(relative, isDirectory: false)))
                {
                    yield return file;
                }
            }

            foreach (var child in Directory.EnumerateDirectories(directory, "*", options).OrderDescending(StringComparer.Ordinal))
            {
                var relative = RelativePath(root, child);
                if (enterDirectory(relative) && (gitIgnore is null || !gitIgnore.IsIgnored(relative, isDirectory: true)))
                {
                    pending.Push(child);
                }
            }
        }
    }

    /// <summary>Gets <paramref name="path"/> relative to <paramref name="root"/>, with <c>/</c> separators.</summary>
    public static string RelativePath(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
