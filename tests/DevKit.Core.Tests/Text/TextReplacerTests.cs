using System.Text.RegularExpressions;
using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class TextReplacerTests
{
    private static TextReplacer Literal(string find, string replacement, bool ignoreCase = false) =>
        new(new ReplaceOptions { Find = find, Replacement = replacement, IgnoreCase = ignoreCase });

    private static TextReplacer Regex(string pattern, string replacement, bool ignoreCase = false) =>
        new(new ReplaceOptions { Find = pattern, Replacement = replacement, UseRegex = true, IgnoreCase = ignoreCase });

    [Theory]
    [InlineData("foo bar foo", "foo", "baz", "baz bar baz", 2)]
    [InlineData("aaaa", "aa", "b", "bb", 2)]
    [InlineData("no match", "xyz", "q", "no match", 0)]
    [InlineData("price: 5", "5", "$1", "price: $1", 1)]
    [InlineData("é café É", "é", "e", "e cafe É", 2)]
    public void Replaces_literal_text(string input, string find, string replacement, string expected, int count)
    {
        var result = Literal(find, replacement).Replace(input);

        result.Text.ShouldBe(expected);
        result.Count.ShouldBe(count);
        result.Original.ShouldBe(input);
    }

    [Fact]
    public void Literal_matching_can_ignore_case()
    {
        var result = Literal("todo", "DONE", ignoreCase: true).Replace("TODO, ToDo, todo");

        result.Text.ShouldBe("DONE, DONE, DONE");
        result.MatchIndexes.ShouldBe([0, 6, 12]);
    }

    [Theory]
    [InlineData(@"(\w+)@(\w+)\.com", "$2 at $1", "mail ada@example.com now", "mail example at ada now", 1)]
    [InlineData(@"(?<year>\d{4})-(?<month>\d{2})", "${month}/${year}", "2026-12 and 2025-01", "12/2026 and 01/2025", 2)]
    [InlineData("^", "> ", "a\nb\n", "> a\n> b\n> ", 3)]
    [InlineData(@"\s+$", "", "trailing  \nspaces\t\nnone", "trailing\nspaces\nnone", 2)]
    public void Replaces_regex_matches_in_multiline_mode(string pattern, string replacement, string input, string expected, int count)
    {
        var result = Regex(pattern, replacement).Replace(input);

        result.Text.ShouldBe(expected);
        result.Count.ShouldBe(count);
    }

    [Fact]
    public void Regex_matching_can_ignore_case()
    {
        Regex("hello", "bye", ignoreCase: true).Replace("Hello HELLO").Text.ShouldBe("bye bye");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_search_text_is_rejected_instead_of_looping_forever(bool useRegex)
    {
        var ex = Should.Throw<ArgumentException>(
            () => new TextReplacer(new ReplaceOptions { Find = "", Replacement = "x", UseRegex = useRegex }));

        ex.Message.ShouldStartWith("The search text must not be empty.");
    }

    [Theory]
    [InlineData("(unclosed")]
    [InlineData("[a-")]
    [InlineData("*leading")]
    public void Invalid_regex_is_reported_as_an_argument_error(string pattern)
    {
        var ex = Should.Throw<ArgumentException>(() => Regex(pattern, "x"));

        ex.Message.ShouldStartWith($"Not a valid regular expression: Invalid pattern '{pattern}' at offset ");
        ex.InnerException.ShouldBeOfType<RegexParseException>();
    }

    [Fact]
    public void Catastrophic_backtracking_hits_the_timeout()
    {
        var replacer = new TextReplacer(new ReplaceOptions
        {
            Find = "(a+)+$",
            Replacement = "x",
            UseRegex = true,
            RegexTimeout = TimeSpan.FromMilliseconds(50),
        });

        Should.Throw<RegexMatchTimeoutException>(() => replacer.Replace(new string('a', 40) + "!"));
    }

    [Fact]
    public void Default_timeout_is_five_seconds()
    {
        new ReplaceOptions { Find = "a", Replacement = "b" }.RegexTimeout.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Matched_lines_are_numbered_from_one_without_duplicates()
    {
        const string text = "alpha beta\r\ngamma\nbeta beta\nlast beta";

        var lines = Literal("beta", "B").Replace(text).GetMatchedLines();

        lines.ShouldBe([new MatchedLine(1, "alpha beta"), new MatchedLine(3, "beta beta"), new MatchedLine(4, "last beta")]);
    }

    [Fact]
    public void No_matches_means_no_matched_lines()
    {
        Literal("zzz", "y").Replace("a\nb").GetMatchedLines().ShouldBeEmpty();
    }
}
