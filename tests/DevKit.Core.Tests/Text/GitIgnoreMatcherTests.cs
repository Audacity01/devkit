using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class GitIgnoreMatcherTests
{
    private static GitIgnoreMatcher Matcher(string rootGitIgnore, bool ignoreCase = false)
    {
        var matcher = new GitIgnoreMatcher(ignoreCase);
        matcher.Add("", rootGitIgnore);
        return matcher;
    }

    [Theory]
    [InlineData("app.log", true)]
    [InlineData("src/deep/app.log", true)]
    [InlineData("app.log.txt", false)]
    [InlineData("logs.d/app.txt", false)]
    public void A_pattern_without_a_slash_matches_a_name_at_any_depth(string path, bool expected)
    {
        Matcher("*.log").IsIgnored(path, isDirectory: false).ShouldBe(expected);
    }

    [Theory]
    [InlineData("build", true)]
    [InlineData("src/build", false)]
    [InlineData("build.txt", false)]
    public void A_leading_slash_anchors_the_pattern_to_its_directory(string path, bool expected)
    {
        Matcher("/build").IsIgnored(path, isDirectory: true).ShouldBe(expected);
    }

    [Theory]
    [InlineData("doc/notes.txt", true)]
    [InlineData("doc/api/notes.txt", false)]
    [InlineData("src/doc/notes.txt", false)]
    public void A_slash_in_the_middle_also_anchors_the_pattern(string path, bool expected)
    {
        Matcher("doc/*.txt").IsIgnored(path, isDirectory: false).ShouldBe(expected);
    }

    [Theory]
    [InlineData("logs", true, true)]
    [InlineData("src/logs", true, true)]
    [InlineData("logs", false, false)]
    [InlineData("src/logs", false, false)]
    public void A_trailing_slash_matches_directories_only(string path, bool isDirectory, bool expected)
    {
        Matcher("logs/").IsIgnored(path, isDirectory).ShouldBe(expected);
    }

    [Theory]
    [InlineData("**/temp", "temp", true)]
    [InlineData("**/temp", "a/b/temp", true)]
    [InlineData("**/temp", "a/temp2", false)]
    [InlineData("docs/**/*.md", "docs/a.md", true)]
    [InlineData("docs/**/*.md", "docs/x/y/a.md", true)]
    [InlineData("docs/**/*.md", "src/docs/a.md", false)]
    [InlineData("cache/**", "cache/a", true)]
    [InlineData("cache/**", "cache/x/y", true)]
    [InlineData("cache/**", "cache", false)]
    [InlineData("a/**/b", "a/b", true)]
    [InlineData("a/**/b", "a/x/y/b", true)]
    [InlineData("a**b", "a/x/b", false)]
    public void Double_stars_match_any_number_of_directories(string pattern, string path, bool expected)
    {
        Matcher(pattern).IsIgnored(path, isDirectory: false).ShouldBe(expected);
    }

    [Fact]
    public void Negation_re_includes_a_path_and_the_last_matching_pattern_wins()
    {
        var matcher = Matcher("*.log\n!keep.log\nnoisy/keep.log\n");

        matcher.IsIgnored("app.log", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("keep.log", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("src/keep.log", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("noisy/keep.log", isDirectory: false).ShouldBeTrue();
    }

    [Fact]
    public void Comments_blank_lines_a_bom_and_crlf_line_endings_are_handled()
    {
        var matcher = Matcher((char)0xFEFF + "# build output\r\n\r\n   \r\nbin/\r\n#*.txt\r\n*.tmp");

        matcher.IsIgnored("bin", isDirectory: true).ShouldBeTrue();
        matcher.IsIgnored("cache.tmp", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("notes.txt", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("# build output", isDirectory: false).ShouldBeFalse();
    }

    [Theory]
    [InlineData(@"\#notes", "#notes", true)]
    [InlineData(@"\!important", "!important", true)]
    [InlineData("trailing   ", "trailing", true)]
    [InlineData("trailing   ", "trailing   ", false)]
    [InlineData(@"space\ ", "space ", true)]
    [InlineData(@"space\ ", "space", false)]
    [InlineData(@"two\  ", "two ", true)]
    [InlineData("  leading", "  leading", true)]
    [InlineData(@"Generated\ Files/", "Generated Files", true)]
    public void Escapes_and_spaces_follow_git(string pattern, string path, bool expected)
    {
        Matcher(pattern).IsIgnored(path, isDirectory: true).ShouldBe(expected);
    }

    [Fact]
    public void A_deeper_gitignore_takes_precedence_over_a_parent_one()
    {
        var matcher = new GitIgnoreMatcher(ignoreCase: false);
        matcher.Add("", "*.log\n");
        matcher.Add("src", "!debug.log\n");
        matcher.Add("src/legacy", "debug.log\n");

        matcher.IsIgnored("debug.log", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("tests/debug.log", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("src/debug.log", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("src/sub/debug.log", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("src/legacy/debug.log", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("src/trace.log", isDirectory: false).ShouldBeTrue();
    }

    [Fact]
    public void Patterns_apply_only_below_their_gitignore_and_are_anchored_there()
    {
        var matcher = new GitIgnoreMatcher(ignoreCase: false);
        matcher.Add("web", "/dist\nassets/*.map\n");

        matcher.IsIgnored("web/dist", isDirectory: true).ShouldBeTrue();
        matcher.IsIgnored("dist", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("web/src/dist", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("web/assets/app.js.map", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("web/src/assets/app.js.map", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("api/assets/app.js.map", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("website/dist", isDirectory: true).ShouldBeFalse();
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData("vendor/lib/.git", false)]
    public void A_path_named_dot_git_is_always_ignored(string path, bool isDirectory)
    {
        var matcher = Matcher("!.git\n!.git/\n");

        matcher.IsIgnored(path, isDirectory).ShouldBeTrue();
        matcher.IsIgnored(".github", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored(".gitignore", isDirectory: false).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Matching_can_ignore_case(bool ignoreCase, bool expected)
    {
        var matcher = new GitIgnoreMatcher(ignoreCase);
        matcher.Add("Web", "*.LOG\n/Build/\n");

        matcher.IgnoreCase.ShouldBe(ignoreCase);
        matcher.IsIgnored("Web/app.log", isDirectory: false).ShouldBe(expected);
        matcher.IsIgnored("Web/build", isDirectory: true).ShouldBe(expected);
        matcher.IsIgnored("WEB/app.log", isDirectory: false).ShouldBe(expected);
        matcher.IsIgnored(".GIT", isDirectory: true).ShouldBe(expected);
        matcher.IsIgnored("Web/app.txt", isDirectory: false).ShouldBeFalse();
    }

    [Fact]
    public void A_nested_repository_follows_only_its_own_gitignore_files()
    {
        var matcher = new GitIgnoreMatcher(ignoreCase: false);
        matcher.Add("", "*.txt\nlib/\n/vendor/old/\n");
        matcher.Add("vendor/sub", "*.md\n!keep.md\n");
        matcher.AddNestedRepository("vendor/sub");
        matcher.AddNestedRepository("vendor/old/");

        matcher.IsIgnored("notes.txt", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("vendor/notes.txt", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("vendor/sub", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("vendor/sub/notes.txt", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("vendor/sub/deep/notes.txt", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("vendor/sub/lib", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("vendor/sub/readme.md", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("vendor/sub/deep/readme.md", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("vendor/sub/keep.md", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("vendor/sub/.git", isDirectory: false).ShouldBeTrue();

        // The nested repository's own directory still follows the patterns above it.
        matcher.IsIgnored("vendor/old", isDirectory: true).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void The_top_cannot_be_a_nested_repository(string directory)
    {
        var matcher = Matcher("*.txt");
        matcher.AddNestedRepository(directory);

        matcher.IsIgnored("notes.txt", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("src/notes.txt", isDirectory: false).ShouldBeTrue();
    }

    [Fact]
    public void A_typical_dotnet_gitignore_works()
    {
        var matcher = Matcher("""
            [Bb]in/
            [Oo]bj/
            *.user
            *.rsp
            !Directory.Build.rsp
            **/[Pp]ackages/*
            !**/[Pp]ackages/build/
            *.[Cc]ache
            !?*.[Cc]ache/
            """);

        matcher.IsIgnored("src/App/bin", isDirectory: true).ShouldBeTrue();
        matcher.IsIgnored("src/App/Bin", isDirectory: true).ShouldBeTrue();
        matcher.IsIgnored("src/App/binary.cs", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("App.csproj.user", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("build.rsp", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("Directory.Build.rsp", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("packages/Newtonsoft.Json", isDirectory: true).ShouldBeTrue();
        matcher.IsIgnored("lib/Packages/x.nupkg", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("packages/build", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("project.assets.cache", isDirectory: false).ShouldBeTrue();
        matcher.IsIgnored("tools.cache", isDirectory: true).ShouldBeFalse();
    }

    [Theory]
    [InlineData("!")]
    [InlineData("/")]
    [InlineData("!/")]
    [InlineData("//")]
    [InlineData("[unterminated")]
    [InlineData(@"trailing\")]
    [InlineData("#comment")]
    public void Patterns_that_can_match_nothing_are_harmless(string pattern)
    {
        var matcher = Matcher(pattern + "\n*.txt\n");

        matcher.IsIgnored("a", isDirectory: true).ShouldBeFalse();
        matcher.IsIgnored("trailing", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("[unterminated", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("notes.txt", isDirectory: false).ShouldBeTrue();
    }

    [Fact]
    public void Patterns_added_later_for_the_same_directory_take_precedence()
    {
        var matcher = Matcher("*.txt");
        matcher.Add("/", "!keep.txt");
        matcher.Add("", "");

        matcher.IsIgnored("keep.txt", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("other.txt", isDirectory: false).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void The_top_is_never_ignored(string path)
    {
        Matcher("*\n**").IsIgnored(path, isDirectory: true).ShouldBeFalse();
    }

    [Fact]
    public void Without_patterns_nothing_else_is_ignored()
    {
        var matcher = new GitIgnoreMatcher(ignoreCase: false);

        matcher.IsIgnored("a.txt", isDirectory: false).ShouldBeFalse();
        matcher.IsIgnored("src/bin", isDirectory: true).ShouldBeFalse();
    }

    [Fact]
    public void Arguments_must_not_be_null()
    {
        var matcher = new GitIgnoreMatcher(ignoreCase: false);

        Should.Throw<ArgumentNullException>(() => matcher.Add(null!, ""));
        Should.Throw<ArgumentNullException>(() => matcher.Add("", null!));
        Should.Throw<ArgumentNullException>(() => matcher.IsIgnored(null!, isDirectory: false));
        Should.Throw<ArgumentNullException>(() => matcher.AddNestedRepository(null!));
    }

    [Fact]
    public void The_file_name_is_dot_gitignore()
    {
        GitIgnoreMatcher.FileName.ShouldBe(".gitignore");
    }
}
