namespace DevKit.Core.Text;

/// <summary>
/// Glob matching with git's <c>wildmatch</c> rules for paths, as used by <c>.gitignore</c> patterns: <c>*</c> and
/// <c>?</c> never match <c>/</c>; <c>**</c> as a whole path segment matches any number of directories; <c>[...]</c>
/// matches one character from a set with ranges, <c>!</c> or <c>^</c> negation and POSIX classes such as
/// <c>[:digit:]</c>; and <c>\</c> makes the next character literal. A malformed pattern, such as one with an
/// unterminated <c>[</c>, matches nothing.
/// </summary>
/// <remarks>
/// A port of <c>dowild</c> in git's <c>wildmatch.c</c>, including its early exits that keep patterns with many stars
/// fast. It differs in two details: it compares UTF-16 characters where git compares bytes, so <c>?</c> matches one
/// character such as <c>é</c>; and when ignoring case, an upper-case letter listed in a set or escaped, as in
/// <c>[X]</c> or <c>\X</c>, matches either case, where git (which folds only the text) matches it against neither.
/// </remarks>
internal static class Wildmatch
{
    private enum Result
    {
        NoMatch,
        Match,

        /// <summary>The text ran out: no shorter suffix of the text can match either, so every caller can stop.</summary>
        AbortAll,

        /// <summary>A single <c>*</c> reached a <c>/</c>: only an enclosing <c>**</c> can still produce a match.</summary>
        AbortToStarStar,
    }

    /// <summary>Gets whether <paramref name="text"/> matches the whole of <paramref name="pattern"/>.</summary>
    /// <param name="pattern">The glob.</param>
    /// <param name="text">A path with <c>/</c> separators.</param>
    /// <param name="ignoreCase">Whether letters match regardless of case.</param>
    public static bool IsMatch(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text, bool ignoreCase) =>
        Match(pattern, text, ignoreCase) == Result.Match;

    private static Result Match(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text, bool ignoreCase)
    {
        var t = 0;
        for (var p = 0; p < pattern.Length; p++, t++)
        {
            var pc = pattern[p];
            if (t == text.Length && pc != '*')
            {
                return Result.AbortAll;
            }

            switch (pc)
            {
                case '\\':
                    // The next character is literal; a trailing backslash matches nothing.
                    if (++p == pattern.Length || !CharEquals(pattern[p], text[t], ignoreCase))
                    {
                        return Result.NoMatch;
                    }

                    continue;

                case '?':
                    if (text[t] == '/')
                    {
                        return Result.NoMatch;
                    }

                    continue;

                case '*':
                    if (MatchStars(pattern, ref p, text, ref t, ignoreCase) is { } starResult)
                    {
                        return starResult;
                    }

                    // "*/" consumed the rest of a path segment; the loop now steps over the '/' in both.
                    continue;

                case '[':
                    if (!MatchSet(pattern, ref p, text[t], ignoreCase, out var setResult))
                    {
                        return setResult;
                    }

                    continue;

                default:
                    if (!CharEquals(pc, text[t], ignoreCase))
                    {
                        return Result.NoMatch;
                    }

                    continue;
            }
        }

        return t == text.Length ? Result.Match : Result.NoMatch;
    }

    /// <summary>
    /// Matches the run of <c>*</c> at <paramref name="p"/> together with the rest of the pattern. Returns
    /// <see langword="null"/> when the stars are followed by <c>/</c> and matched the rest of the current path segment:
    /// then <paramref name="p"/> and <paramref name="t"/> both point at a <c>/</c> and matching continues.
    /// </summary>
    private static Result? MatchStars(ReadOnlySpan<char> pattern, ref int p, ReadOnlySpan<char> text, ref int t, bool ignoreCase)
    {
        var matchSlash = false;
        if (++p < pattern.Length && pattern[p] == '*')
        {
            var before = p - 2;
            while (++p < pattern.Length && pattern[p] == '*')
            {
            }

            // "**" crosses directories only as a whole segment: at the start or after '/', and at the end or before '/'.
            // Anywhere else it is an ordinary '*'.
            if ((before < 0 || pattern[before] == '/')
                && (p == pattern.Length || pattern[p] == '/' || (pattern[p] == '\\' && p + 1 < pattern.Length && pattern[p + 1] == '/')))
            {
                // "**/" may also match no directory at all, so "a/**/b" matches "a/b".
                if (p < pattern.Length && pattern[p] == '/' && Match(pattern[(p + 1)..], text[t..], ignoreCase) == Result.Match)
                {
                    return Result.Match;
                }

                matchSlash = true;
            }
        }

        if (p == pattern.Length)
        {
            // A trailing "**" matches everything that is left; a trailing '*' only the rest of the current segment.
            return matchSlash || !text[t..].Contains('/') ? Result.Match : Result.AbortToStarStar;
        }

        if (!matchSlash && pattern[p] == '/')
        {
            var slash = text[t..].IndexOf('/');
            if (slash < 0)
            {
                return Result.AbortAll;
            }

            t += slash;
            return null;
        }

        while (t < text.Length)
        {
            if (!IsGlobSpecial(pattern[p]))
            {
                // A literal follows the stars, so skip straight to its next occurrence. If there is none, no later
                // start can match either: give up entirely, or (for '*', which stopped at a '/') let a "**" go on.
                var literal = pattern[p];
                while (t < text.Length && (matchSlash || text[t] != '/') && !CharEquals(literal, text[t], ignoreCase))
                {
                    t++;
                }

                if (t == text.Length || !CharEquals(literal, text[t], ignoreCase))
                {
                    return matchSlash ? Result.AbortAll : Result.AbortToStarStar;
                }
            }

            var matched = Match(pattern[p..], text[t..], ignoreCase);
            if (matched != Result.NoMatch)
            {
                if (!matchSlash || matched != Result.AbortToStarStar)
                {
                    return matched;
                }
            }
            else if (!matchSlash && text[t] == '/')
            {
                return Result.AbortToStarStar;
            }

            t++;
        }

        return Result.AbortAll;
    }

    /// <summary>
    /// Matches the set that opens with the <c>[</c> at <paramref name="p"/> against <paramref name="c"/>, leaving
    /// <paramref name="p"/> on the closing <c>]</c>. Returns <see langword="false"/> with the result to report when
    /// the character is not in the set or the set is malformed.
    /// </summary>
    private static bool MatchSet(ReadOnlySpan<char> pattern, ref int p, char c, bool ignoreCase, out Result failure)
    {
        failure = Result.AbortAll;
        if (++p == pattern.Length)
        {
            return false;
        }

        var negated = pattern[p] is '!' or '^';
        if (negated && ++p == pattern.Length)
        {
            return false;
        }

        var matched = false;
        var previous = '\0'; // The last single character, which can start a range; '\0' when there is none.

        // The first member is taken literally even if it is ']', so "[]]" matches "]".
        do
        {
            var pc = pattern[p];
            if (pc == '\\')
            {
                if (++p == pattern.Length)
                {
                    return false;
                }

                pc = pattern[p];
                matched |= CharEquals(pc, c, ignoreCase);
            }
            else if (pc == '-' && previous != '\0' && p + 1 < pattern.Length && pattern[p + 1] != ']')
            {
                pc = pattern[++p];
                if (pc == '\\')
                {
                    if (++p == pattern.Length)
                    {
                        return false;
                    }

                    pc = pattern[p];
                }

                matched |= InRange(c, previous, pc, ignoreCase);
                pc = '\0';
            }
            else if (pc == '[' && p + 1 < pattern.Length && pattern[p + 1] == ':')
            {
                var nameStart = p + 2;
                var close = pattern[nameStart..].IndexOf(']');
                if (close < 0)
                {
                    return false;
                }

                close += nameStart;
                if (close - 1 < nameStart || pattern[close - 1] != ':')
                {
                    // Not a "[:class:]": the '[' is an ordinary member and the set continues after it.
                    matched |= c == '[';
                }
                else
                {
                    if (MatchClass(pattern[nameStart..(close - 1)], c, ignoreCase) is not { } inClass)
                    {
                        return false;
                    }

                    matched |= inClass;
                    p = close;
                    pc = '\0';
                }
            }
            else
            {
                matched |= CharEquals(pc, c, ignoreCase);
            }

            previous = pc;
            if (++p == pattern.Length)
            {
                return false;
            }
        }
        while (pattern[p] != ']');

        // Like '?' and '*', a set never matches the directory separator.
        failure = Result.NoMatch;
        return matched != negated && c != '/';
    }

    /// <summary>Tests a POSIX character class (ASCII only, as in git); <see langword="null"/> for an unknown name.</summary>
    private static bool? MatchClass(ReadOnlySpan<char> name, char c, bool ignoreCase) => name switch
    {
        "alnum" => char.IsAsciiLetterOrDigit(c),
        "alpha" => char.IsAsciiLetter(c),
        "blank" => c is ' ' or '\t',
        "cntrl" => c < ' ' || c == '\x7F',
        "digit" => char.IsAsciiDigit(c),
        "graph" => c is > ' ' and < '\x7F',
        "lower" => char.IsAsciiLetterLower(c) || (ignoreCase && char.IsAsciiLetterUpper(c)),
        "print" => c is >= ' ' and < '\x7F',
        "punct" => c is > ' ' and < '\x7F' && !char.IsAsciiLetterOrDigit(c),
        "space" => c is ' ' or (>= '\t' and <= '\r'),
        "upper" => char.IsAsciiLetterUpper(c) || (ignoreCase && char.IsAsciiLetterLower(c)),
        "xdigit" => char.IsAsciiHexDigit(c),
        _ => null,
    };

    private static bool InRange(char c, char low, char high, bool ignoreCase)
    {
        return Within(c) || (ignoreCase && (Within(char.ToLowerInvariant(c)) || Within(char.ToUpperInvariant(c))));

        bool Within(char x) => x >= low && x <= high;
    }

    private static bool CharEquals(char a, char b, bool ignoreCase) =>
        a == b || (ignoreCase && char.ToLowerInvariant(a) == char.ToLowerInvariant(b));

    private static bool IsGlobSpecial(char c) => c is '*' or '?' or '[' or '\\';
}
