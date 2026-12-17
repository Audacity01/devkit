namespace DevKit.Core.Text;

/// <summary>
/// A file path or glob from the command line, such as <c>appsettings.json</c> or <c>src/**/appsettings*.json</c>, split
/// into the leading part without wildcards, <see cref="BasePath"/>, and the <see cref="Glob"/> that files below it must
/// match.
/// </summary>
/// <remarks>
/// <para>
/// Separators may be <c>/</c> or <c>\</c>, and a leading <c>./</c> is ignored. The glob is matched against paths relative
/// to <see cref="BasePath"/> with <see cref="Wildmatch"/>'s rules for paths, as in a shell with <c>globstar</c>:
/// <c>*</c> and <c>?</c> match within one file or directory name, <c>**</c> as a whole name matches any number of
/// directories (none included), and <c>[...]</c> matches one character from a set. Letters match regardless of case,
/// on every operating system.
/// </para>
/// <para>
/// A pattern without <c>*</c> or <c>?</c> is a plain path, even with brackets (as in <c>pages/[id].json</c>), and its
/// <see cref="Glob"/> is <see langword="null"/>. Since <c>\</c> is a separator, wildcards cannot be escaped.
/// </para>
/// </remarks>
public sealed class PathPattern
{
    private const string GlobStar = "**";

    private static readonly char[] s_wildcards = ['*', '?', '['];

    private readonly string[] _globSegments;

    private PathPattern(string text, string basePath, string? glob)
    {
        Text = text;
        BasePath = basePath;
        Glob = glob;
        _globSegments = glob?.Split('/') ?? [];
    }

    /// <summary>Gets the pattern as it was given.</summary>
    public string Text { get; }

    /// <summary>
    /// Gets the leading part of the pattern that has no wildcards, with <c>/</c> separators: for a glob, the directory to
    /// search (empty for the current directory); for a plain path, the whole path. It may be absolute, such as
    /// <c>/srv/app</c> or <c>C:/</c>, or start with <c>..</c>.
    /// </summary>
    public string BasePath { get; }

    /// <summary>Gets the part from the first name with a wildcard on, or <see langword="null"/> for a plain path.</summary>
    public string? Glob { get; }

    /// <summary>Parses a pattern.</summary>
    /// <exception cref="ArgumentException">The pattern is empty or only white space.</exception>
    public static PathPattern Parse(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (string.IsNullOrWhiteSpace(pattern))
        {
            throw new ArgumentException("A file pattern cannot be empty.", nameof(pattern));
        }

        var path = pattern.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal) && path.Length > 2)
        {
            path = path[2..];
        }

        if (path.AsSpan().IndexOfAny('*', '?') < 0)
        {
            return new PathPattern(pattern, path, glob: null); // even with brackets, as in pages/[id].json
        }

        var segments = path.Split('/');
        var first = Array.FindIndex(segments, segment => segment.IndexOfAny(s_wildcards) >= 0);
        var basePath = string.Join('/', segments[..first]);
        if (first > 0 && (basePath.Length == 0 || basePath.EndsWith(':')))
        {
            basePath += "/"; // the root, as in "/*.json", or a drive's root, as in "C:/*.json" ("C:" is a relative path)
        }

        return new PathPattern(pattern, basePath, string.Join('/', segments[first..]));
    }

    /// <summary>Gets whether a file matches the glob; always <see langword="false"/> for a plain path.</summary>
    /// <param name="relativePath">The file's path relative to <see cref="BasePath"/>, with <c>/</c> separators.</param>
    public bool IsMatch(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        return Glob is not null && Wildmatch.IsMatch(Glob, relativePath, ignoreCase: true);
    }

    /// <summary>
    /// Gets whether a file below a directory could match the glob, so that a search can skip directories that cannot
    /// hold a match: with <c>src/*/appsettings.json</c> as the glob, only directories named <c>src</c> and the
    /// directories directly in them are worth entering.
    /// </summary>
    /// <param name="relativeDirectory">The directory's path relative to <see cref="BasePath"/>, with <c>/</c> separators.</param>
    public bool CanMatchBelow(string relativeDirectory)
    {
        ArgumentNullException.ThrowIfNull(relativeDirectory);

        if (Glob is null)
        {
            return false;
        }

        var names = relativeDirectory.Split('/');
        for (var i = 0; i < names.Length; i++)
        {
            if (i < _globSegments.Length && _globSegments[i] == GlobStar)
            {
                return true; // any depth from here on
            }

            // The last segment names files, so a directory must match one of the segments before it.
            if (i >= _globSegments.Length - 1 || !Wildmatch.IsMatch(_globSegments[i], names[i], ignoreCase: true))
            {
                return false;
            }
        }

        return true;
    }
}
