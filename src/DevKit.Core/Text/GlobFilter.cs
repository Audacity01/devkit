using Microsoft.Extensions.FileSystemGlobbing;

namespace DevKit.Core.Text;

/// <summary>
/// Decides which files a directory-wide replace touches, from <c>--include</c> and <c>--exclude</c> globs matched
/// against paths relative to the root (always with <c>/</c> separators, case-insensitive). A glob without a
/// <c>/</c> matches a file or directory name at any depth, so <c>*.cs</c> means every C# file and <c>generated</c>
/// excludes every directory of that name; a glob that starts with or contains <c>/</c> is matched from the root.
/// Version-control and build-output directories are always skipped.
/// </summary>
public sealed class GlobFilter
{
    /// <summary>Directory names that are never descended into.</summary>
    public static IReadOnlySet<string> AlwaysExcludedDirectories { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".hg", ".svn", "bin", "obj", "node_modules" };

    private readonly Matcher? _include;
    private readonly Matcher _exclude = new(StringComparison.OrdinalIgnoreCase);

    /// <summary>Creates a filter. With no include globs, every file is included.</summary>
    public GlobFilter(IEnumerable<string> include, IEnumerable<string> exclude)
    {
        ArgumentNullException.ThrowIfNull(include);
        ArgumentNullException.ThrowIfNull(exclude);

        foreach (var pattern in include.Select(Normalize).Where(p => p.Length > 0))
        {
            _include ??= new Matcher(StringComparison.OrdinalIgnoreCase);
            _include.AddInclude(pattern);
        }

        foreach (var pattern in exclude.Select(Normalize).Where(p => p.Length > 0))
        {
            _exclude.AddInclude(pattern);
            _exclude.AddInclude(pattern + "/**");
        }
    }

    /// <summary>Gets whether the walk should enter a directory.</summary>
    /// <param name="relativePath">The directory path relative to the root.</param>
    public bool ShouldEnterDirectory(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var path = ToGlobPath(relativePath);
        var name = path[(path.LastIndexOf('/') + 1)..];
        return !AlwaysExcludedDirectories.Contains(name) && !_exclude.Match(path).HasMatches;
    }

    /// <summary>Gets whether a file is selected.</summary>
    /// <param name="relativePath">The file path relative to the root.</param>
    public bool IsMatch(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var path = ToGlobPath(relativePath);
        return (_include is null || _include.Match(path).HasMatches) && !_exclude.Match(path).HasMatches;
    }

    private static string ToGlobPath(string path) => path.Replace('\\', '/').TrimStart('/');

    private static string Normalize(string pattern)
    {
        var p = pattern.Trim().Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }

        var anchored = p.StartsWith('/');
        p = p.Trim('/');
        return p.Length == 0 || anchored || p.Contains('/', StringComparison.Ordinal) ? p : "**/" + p;
    }
}
