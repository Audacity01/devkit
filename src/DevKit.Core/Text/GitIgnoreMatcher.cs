using System.Diagnostics.CodeAnalysis;

namespace DevKit.Core.Text;

/// <summary>
/// Decides which paths git would ignore, given the <c>.gitignore</c> files of a directory tree. Paths are relative
/// to the top of the tree and use <c>/</c> separators.
/// </summary>
/// <remarks>
/// <para>
/// The pattern syntax is that of gitignore(5): blank lines and lines starting with <c>#</c> are skipped; trailing
/// spaces are dropped unless escaped with <c>\</c>; <c>\</c> makes the next character literal (<c>\#</c>, <c>\!</c>);
/// a leading <c>!</c> re-includes what an earlier pattern ignored; a trailing <c>/</c> matches directories only; a
/// pattern with a <c>/</c> at the start or in the middle is anchored at the directory of its <c>.gitignore</c>,
/// while one without matches a name at any depth below it; and <c>*</c>, <c>?</c>, <c>[...]</c> and <c>**</c>
/// follow <see cref="Wildmatch"/>.
/// </para>
/// <para>
/// As in git, patterns in a deeper <c>.gitignore</c> take precedence over those above it, and within one file the
/// last matching pattern wins. A path inside an ignored directory cannot be re-included, so a caller walking a tree
/// must not descend into directories this matcher ignores. A path named <c>.git</c> is always ignored, and the paths
/// in a nested repository follow only that repository's own <c>.gitignore</c> files (see
/// <see cref="AddNestedRepository"/>).
/// </para>
/// </remarks>
public sealed class GitIgnoreMatcher
{
    /// <summary>The name of the files that hold ignore patterns.</summary>
    public const string FileName = ".gitignore";

    private readonly Dictionary<string, Pattern[]> _patterns;
    private readonly Dictionary<string, Pattern[]>.AlternateLookup<ReadOnlySpan<char>> _patternsByDirectory;
    private readonly HashSet<string> _nestedRepositories;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _nestedRepositoriesByDirectory;

    /// <summary>Creates a matcher with no patterns.</summary>
    /// <param name="ignoreCase">
    /// Whether patterns match regardless of case, like git with <c>core.ignorecase</c>, its default on Windows and macOS.
    /// Directory names then match regardless of case too, so the patterns added for <c>src</c> apply to <c>SRC/a.txt</c>.
    /// </param>
    public GitIgnoreMatcher(bool ignoreCase)
    {
        IgnoreCase = ignoreCase;
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        _patterns = new(comparer);
        _patternsByDirectory = _patterns.GetAlternateLookup<ReadOnlySpan<char>>();
        _nestedRepositories = new(comparer);
        _nestedRepositoriesByDirectory = _nestedRepositories.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>Gets whether patterns match regardless of case.</summary>
    public bool IgnoreCase { get; }

    /// <summary>
    /// Adds the patterns of the <c>.gitignore</c> file in <paramref name="directory"/>. Patterns added later for the
    /// same directory take precedence, as if they came later in the file.
    /// </summary>
    /// <param name="directory">The directory that holds the file, relative to the top; empty for the top itself.</param>
    /// <param name="content">The text of the file.</param>
    public void Add(string directory, string content)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(content);

        var patterns = Parse(content);
        if (patterns.Count == 0)
        {
            return;
        }

        var key = directory.Trim('/');
        _patterns[key] = _patterns.TryGetValue(key, out var existing) ? [.. existing, .. patterns] : [.. patterns];
    }

    /// <summary>
    /// Marks <paramref name="directory"/> as the top of a nested repository, such as a submodule or a repository cloned
    /// inside this one. Git matches the paths in a nested repository only against that repository's own
    /// <c>.gitignore</c> files, so the patterns of the directories above it no longer apply below it. The directory
    /// itself is still matched against them.
    /// </summary>
    /// <param name="directory">The directory, relative to the top; empty (the top itself) is ignored.</param>
    public void AddNestedRepository(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);

        var key = directory.Trim('/');
        if (key.Length > 0)
        {
            _nestedRepositories.Add(key);
        }
    }

    /// <summary>Gets whether git would ignore a path, assuming that none of its parent directories is ignored.</summary>
    /// <param name="relativePath">The path relative to the top, with <c>/</c> separators.</param>
    /// <param name="isDirectory">Whether the path is a directory, which patterns ending in <c>/</c> require.</param>
    public bool IsIgnored(string relativePath, bool isDirectory)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var path = relativePath.AsSpan().Trim('/');
        if (path.IsEmpty)
        {
            return false;
        }

        var nameStart = path.LastIndexOf('/') + 1;
        var name = path[nameStart..];
        if (name.Equals(".git", IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return true;
        }

        // Visit the .gitignore files that apply, from the path's own directory up to the top or to the top of a nested
        // repository: the first match decides.
        for (var slash = nameStart - 1; ; slash = path[..slash].LastIndexOf('/'))
        {
            ReadOnlySpan<char> directory = slash < 0 ? [] : path[..slash];
            if (_patternsByDirectory.TryGetValue(directory, out var patterns))
            {
                var below = path[(slash + 1)..];
                for (var i = patterns.Length - 1; i >= 0; i--)
                {
                    if (patterns[i].IsMatch(below, name, isDirectory, IgnoreCase))
                    {
                        return !patterns[i].Negated;
                    }
                }
            }

            if (slash < 0 || (_nestedRepositories.Count > 0 && _nestedRepositoriesByDirectory.Contains(directory)))
            {
                return false;
            }
        }
    }

    private static List<Pattern> Parse(string content)
    {
        var patterns = new List<Pattern>();
        var text = content.AsSpan();

        // Skip a byte-order mark, as git does.
        if (text.StartsWith((char)0xFEFF))
        {
            text = text[1..];
        }

        foreach (var range in text.Split('\n'))
        {
            if (TryParse(text[range], out var pattern))
            {
                patterns.Add(pattern);
            }
        }

        return patterns;
    }

    private static bool TryParse(ReadOnlySpan<char> line, [NotNullWhen(true)] out Pattern? pattern)
    {
        pattern = null;
        if (line.EndsWith('\r'))
        {
            line = line[..^1];
        }

        if (line.IsEmpty || line[0] == '#')
        {
            return false;
        }

        line = TrimTrailingSpaces(line);
        var negated = line.StartsWith('!');
        if (negated)
        {
            line = line[1..];
        }

        var directoryOnly = line.EndsWith('/');
        if (directoryOnly)
        {
            line = line[..^1];
        }

        // Without a '/' the pattern matches a name at any depth; with one it matches the path from the file's directory.
        var matchesName = !line.Contains('/');
        if (!matchesName && line[0] == '/')
        {
            line = line[1..];
        }

        if (line.IsEmpty)
        {
            return false;
        }

        pattern = new Pattern(line.ToString(), negated, directoryOnly, matchesName);
        return true;
    }

    /// <summary>Drops trailing spaces that are not escaped with a backslash, as git does.</summary>
    private static ReadOnlySpan<char> TrimTrailingSpaces(ReadOnlySpan<char> line)
    {
        var trailingSpaces = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == ' ')
            {
                if (trailingSpaces < 0)
                {
                    trailingSpaces = i;
                }

                continue;
            }

            if (line[i] == '\\' && ++i == line.Length)
            {
                return line;
            }

            trailingSpaces = -1;
        }

        return trailingSpaces < 0 ? line : line[..trailingSpaces];
    }

    private sealed class Pattern(string glob, bool negated, bool directoryOnly, bool matchesName)
    {
        public bool Negated { get; } = negated;

        public bool IsMatch(ReadOnlySpan<char> path, ReadOnlySpan<char> name, bool isDirectory, bool ignoreCase) =>
            (isDirectory || !directoryOnly) && Wildmatch.IsMatch(glob, matchesName ? name : path, ignoreCase);
    }
}
