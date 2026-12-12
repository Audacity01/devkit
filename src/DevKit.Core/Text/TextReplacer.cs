using System.Text;
using System.Text.RegularExpressions;

namespace DevKit.Core.Text;

/// <summary>What <see cref="TextReplacer"/> searches for and what it substitutes.</summary>
public sealed record ReplaceOptions
{
    /// <summary>The default limit on how long one regular-expression scan may run.</summary>
    public static readonly TimeSpan DefaultRegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Gets the literal text, or the pattern when <see cref="UseRegex"/> is set. Must not be empty.</summary>
    public required string Find { get; init; }

    /// <summary>Gets the replacement. With <see cref="UseRegex"/>, <c>$1</c> and <c>${name}</c> refer to groups.</summary>
    public required string Replacement { get; init; }

    /// <summary>Gets a value indicating whether <see cref="Find"/> is a .NET regular expression.</summary>
    public bool UseRegex { get; init; }

    /// <summary>Gets a value indicating whether matching ignores case (culture-invariant).</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>Gets the limit on how long one regular-expression scan may run.</summary>
    public TimeSpan RegexTimeout { get; init; } = DefaultRegexTimeout;
}

/// <summary>
/// Finds and replaces literal text or regular-expression matches in a string. Regular expressions run with a
/// timeout and in multiline mode, so <c>^</c> and <c>$</c> match at line boundaries.
/// </summary>
public sealed class TextReplacer
{
    private readonly ReplaceOptions _options;
    private readonly Regex? _regex;
    private readonly StringComparison _comparison;

    /// <summary>Validates the options and, for regular expressions, compiles the pattern.</summary>
    /// <exception cref="ArgumentException">The search text is empty, or the pattern is not a valid regular expression.</exception>
    public TextReplacer(ReplaceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrEmpty(options.Find))
        {
            throw new ArgumentException("The search text must not be empty.", nameof(options));
        }

        _options = options;
        _comparison = options.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (options.UseRegex)
        {
            var regexOptions = RegexOptions.Multiline | RegexOptions.CultureInvariant;
            if (options.IgnoreCase)
            {
                regexOptions |= RegexOptions.IgnoreCase;
            }

            try
            {
                _regex = new Regex(options.Find, regexOptions, options.RegexTimeout);
            }
            catch (RegexParseException ex)
            {
                throw new ArgumentException($"Not a valid regular expression: {ex.Message}", nameof(options), ex);
            }
        }
    }

    /// <summary>Replaces every match in <paramref name="input"/>.</summary>
    /// <exception cref="RegexMatchTimeoutException">The regular expression ran longer than the timeout.</exception>
    public ReplaceResult Replace(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _regex is null ? ReplaceLiteral(input) : ReplaceRegex(input, _regex);
    }

    private ReplaceResult ReplaceRegex(string input, Regex regex)
    {
        var matches = new List<int>();
        var output = regex.Replace(input, match =>
        {
            matches.Add(match.Index);
            return match.Result(_options.Replacement);
        });
        return new ReplaceResult(input, output, matches);
    }

    private ReplaceResult ReplaceLiteral(string input)
    {
        var find = _options.Find;
        var matches = new List<int>();
        var builder = new StringBuilder(input.Length);
        var start = 0;
        int index;
        while ((index = input.IndexOf(find, start, _comparison)) >= 0)
        {
            matches.Add(index);
            builder.Append(input, start, index - start).Append(_options.Replacement);
            start = index + find.Length;
        }

        if (matches.Count == 0)
        {
            return new ReplaceResult(input, input, matches);
        }

        builder.Append(input, start, input.Length - start);
        return new ReplaceResult(input, builder.ToString(), matches);
    }
}

/// <summary>The outcome of <see cref="TextReplacer.Replace"/>.</summary>
/// <param name="Original">The input text.</param>
/// <param name="Text">The text after replacement.</param>
/// <param name="MatchIndexes">The start index of each match in <paramref name="Original"/>.</param>
public sealed record ReplaceResult(string Original, string Text, IReadOnlyList<int> MatchIndexes)
{
    /// <summary>Gets the number of matches.</summary>
    public int Count => MatchIndexes.Count;

    /// <summary>Gets the lines of <see cref="Original"/> that contain a match start, in order, without duplicates.</summary>
    public IReadOnlyList<MatchedLine> GetMatchedLines()
    {
        var lines = new List<MatchedLine>();
        var lineNumber = 1;
        var lineStart = 0;
        var position = 0;
        foreach (var index in MatchIndexes)
        {
            // Advance to the line that contains this match (match indexes are ascending).
            while (position < index)
            {
                if (Original[position] == '\n')
                {
                    lineNumber++;
                    lineStart = position + 1;
                }

                position++;
            }

            if (lines.Count > 0 && lines[^1].Number == lineNumber)
            {
                continue;
            }

            var lineEnd = Original.IndexOf('\n', lineStart);
            var text = (lineEnd < 0 ? Original[lineStart..] : Original[lineStart..lineEnd]).TrimEnd('\r');
            lines.Add(new MatchedLine(lineNumber, text));
        }

        return lines;
    }
}

/// <summary>A line that contains at least one match.</summary>
/// <param name="Number">The 1-based line number.</param>
/// <param name="Text">The line's content without its line ending.</param>
public sealed record MatchedLine(int Number, string Text);
