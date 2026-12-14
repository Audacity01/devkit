using DevKit.Core.Text;

namespace DevKit.Cli;

/// <summary>
/// Reads the <c>.gitignore</c> files that apply to a directory walk, as git would: the one in each directory the walk
/// enters, plus those in the parent directories of the walk's root up to the top of its git work tree (the nearest
/// directory with a <c>.git</c> entry). Outside a work tree only the files inside the walk count. A directory of the
/// walk that has its own <c>.git</c> entry, such as a submodule, is a nested repository: inside it only its own
/// <c>.gitignore</c> files apply. A <c>.gitignore</c> that is a symbolic link is not read, as in git.
/// </summary>
internal sealed class GitIgnoreFiles
{
    private readonly GitIgnoreMatcher _matcher = new(IgnoreCase);
    private readonly string _top;
    private readonly string _rootPrefix;

    private GitIgnoreFiles(string top, string root)
    {
        _top = top;
        var rootFromTop = ToGitPath(Path.GetRelativePath(top, root));
        _rootPrefix = rootFromTop.Length == 0 ? string.Empty : rootFromTop + "/";
    }

    /// <summary>
    /// Gets whether patterns match regardless of case. This follows git's default <c>core.ignorecase</c>: on Windows
    /// and macOS, whose file systems are case-insensitive, but not on Linux.
    /// </summary>
    public static bool IgnoreCase { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Prepares a walk that starts at <paramref name="root"/> by reading the files in its parent directories.</summary>
    /// <param name="root">The full path of the directory where the walk starts.</param>
    /// <exception cref="IOException">A parent directory's <c>.gitignore</c> could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">A parent directory's <c>.gitignore</c> could not be read.</exception>
    public static GitIgnoreFiles Open(string root)
    {
        // The root and its parents, up to the first directory that holds .git: the top of the work tree.
        var directories = new List<string>();
        for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
        {
            directories.Add(directory.FullName);
            if (Path.Exists(Path.Combine(directory.FullName, ".git")))
            {
                // The walk reads the root's own file; read the ones above it here.
                var files = new GitIgnoreFiles(directory.FullName, root);
                foreach (var parent in directories.Skip(1))
                {
                    files.AddDirectory(parent);
                }

                return files;
            }
        }

        return new GitIgnoreFiles(root, root);
    }

    /// <summary>
    /// Reads the <c>.gitignore</c> in <paramref name="directory"/>, a directory of the walk, if it has one, and notes
    /// whether the directory is the top of a nested repository.
    /// </summary>
    /// <exception cref="IOException">The file exists but could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file exists but could not be read.</exception>
    public void AddDirectory(string directory)
    {
        var relative = ToGitPath(Path.GetRelativePath(_top, directory));
        if (relative.Length > 0 && Path.Exists(Path.Combine(directory, ".git")))
        {
            _matcher.AddNestedRepository(relative);
        }

        var file = new FileInfo(Path.Combine(directory, GitIgnoreMatcher.FileName));
        if (file.Exists && file.LinkTarget is null)
        {
            _matcher.Add(relative, File.ReadAllText(file.FullName));
        }
    }

    /// <summary>Gets whether git would ignore a path that the walk found.</summary>
    /// <param name="relativePath">The path relative to the walk's root, with <c>/</c> separators.</param>
    /// <param name="isDirectory">Whether the path is a directory.</param>
    public bool IsIgnored(string relativePath, bool isDirectory) =>
        _matcher.IsIgnored(_rootPrefix + relativePath, isDirectory);

    /// <summary>Converts a relative path the way the walk does, so that directory keys and lookups agree.</summary>
    private static string ToGitPath(string relativePath) =>
        relativePath == "." ? string.Empty : relativePath.Replace('\\', '/');
}
