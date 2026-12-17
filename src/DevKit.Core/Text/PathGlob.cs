namespace DevKit.Core.Text;

/// <summary>
/// A file pattern such as <c>config/**/appsettings*.json</c>, split into the directory to search and a glob for the
/// paths below it. The glob follows git's wildmatch rules (see <see cref="Wildmatch"/>): <c>*</c> and <c>?</c> stay
/// within one directory, <c>**</c> as a whole path segment spans any number of directories (none included), and
/// <c>[...]</c> matches one character from a set. <c>\</c> is read as a directory separator, like <c>/</c>, on every
/// operating system. Only patterns with a <c>*</c> or <c>?</c> are globs (see <see cref="IsGlob"/>); anything else
/// names one path.
/// </summary>
public sealed class PathGlob
{
    private readonly string _glob;
    private readonly bool _ignoreCase;

    private PathGlob(string baseDirectory, string glob, bool ignoreCase)
    {
        BaseDirectory = baseDirectory;
        _glob = glob;
        _ignoreCase = ignoreCase;
        MaxDepth = glob.Contains("**", StringComparison.Ordinal) ? null : glob.Count(c => c == '/');
    }

    /// <summary>
    /// Gets the directory to search: the segments before the first one with a wildcard, such as <c>config</c> for
    /// <c>config/**/*.json</c>. It is empty when the first segment has one, meaning the current directory, and may be
    /// absolute, such as <c>/srv/app</c> or <c>C:/app</c>.
    /// </summary>
    public string BaseDirectory { get; }

    /// <summary>
    /// Gets how many directories below <see cref="BaseDirectory"/> a match can be: 0 for <c>*.json</c>, 1 for
    /// <c>*/*.json</c>, and <see langword="null"/> (any depth) when the pattern has <c>**</c>.
    /// </summary>
    public int? MaxDepth { get; }

    /// <summary>Gets whether <paramref name="pattern"/> is a glob: whether it has a <c>*</c> or a <c>?</c>.</summary>
    public static bool IsGlob(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return pattern.AsSpan().IndexOfAny('*', '?') >= 0;
    }

    /// <summary>Splits a glob into the directory to search and the pattern for the paths below it.</summary>
    /// <param name="pattern">The glob; see <see cref="IsGlob"/>.</param>
    /// <param name="ignoreCase">Whether letters match regardless of case.</param>
    /// <exception cref="ArgumentException">The pattern has no <c>*</c> or <c>?</c>.</exception>
    public static PathGlob Parse(string pattern, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (!IsGlob(pattern))
        {
            throw new ArgumentException($"'{pattern}' has no * or ?, so it is a path, not a glob.", nameof(pattern));
        }

        var segments = pattern.Replace('\\', '/').Split('/');
        var first = Array.FindIndex(segments, segment => segment.AsSpan().IndexOfAny("*?[") >= 0);
        var baseDirectory = string.Join('/', segments[..first]);
        if (first > 0 && (baseDirectory.Length == 0 || baseDirectory.EndsWith(':')))
        {
            // The root, "/" (the first segment of "/a" is empty), or a drive's root such as "C:/".
            baseDirectory += "/";
        }

        return new PathGlob(baseDirectory, string.Join('/', segments[first..]), ignoreCase);
    }

    /// <summary>Gets whether a path below <see cref="BaseDirectory"/> matches.</summary>
    /// <param name="relativePath">The path relative to <see cref="BaseDirectory"/>, with <c>/</c> or <c>\</c> separators.</param>
    public bool IsMatch(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        return Wildmatch.IsMatch(_glob, relativePath.Replace('\\', '/'), _ignoreCase);
    }

    /// <summary>
    /// Gets whether a file below a directory could match, so that a search can skip the directories that cannot hold a
    /// match. It matches the directory's names against the glob's, which <see cref="MaxDepth"/> does not: for
    /// <c>*/config/*.json</c>, a search enters every directory directly below <see cref="BaseDirectory"/> but, below
    /// those, only directories named <c>config</c>.
    /// </summary>
    /// <param name="relativeDirectory">The directory's path relative to <see cref="BaseDirectory"/>, with <c>/</c> or <c>\</c> separators.</param>
    public bool CanMatchBelow(string relativeDirectory)
    {
        ArgumentNullException.ThrowIfNull(relativeDirectory);

        var segments = _glob.Split('/');
        var names = relativeDirectory.Replace('\\', '/').Split('/');
        for (var i = 0; i < names.Length; i++)
        {
            if (i < segments.Length && segments[i] == "**")
            {
                return true; // any depth from here on
            }

            // The last segment names the files, so a directory must match one of the segments before it.
            if (i >= segments.Length - 1 || !Wildmatch.IsMatch(segments[i], names[i], _ignoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
