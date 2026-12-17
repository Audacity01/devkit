using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class PathGlobTests
{
    [Theory]
    [InlineData("*.json", true)]
    [InlineData("config/app?.json", true)]
    [InlineData("**/appsettings.json", true)]
    [InlineData("appsettings.json", false)]
    [InlineData("pages/[id].json", false)]
    [InlineData("", false)]
    public void Only_a_star_or_a_question_mark_makes_a_glob(string pattern, bool expected)
    {
        PathGlob.IsGlob(pattern).ShouldBe(expected);
    }

    [Theory]
    [InlineData("*.json", "", 0)]
    [InlineData("config/*.json", "config", 0)]
    [InlineData("src/*/appsettings.json", "src", 1)]
    [InlineData("src/*/*/appsettings.json", "src", 2)]
    [InlineData("config/**/*.json", "config", null)]
    [InlineData("**/appsettings*.json", "", null)]
    [InlineData("./config/*.json", "./config", 0)]
    [InlineData("../shared/*.json", "../shared", 0)]
    [InlineData("config\\sub\\*.json", "config/sub", 0)]
    [InlineData("/srv/app/*.json", "/srv/app", 0)]
    [InlineData("/*.json", "/", 0)]
    [InlineData("C:/app/*.json", "C:/app", 0)]
    [InlineData("C:\\*.json", "C:/", 0)]
    [InlineData("a[12]/*.json", "", 1)]
    public void Splits_a_glob_into_the_directory_to_search_and_how_deep_to_go(string pattern, string baseDirectory, int? maxDepth)
    {
        var glob = PathGlob.Parse(pattern, ignoreCase: false);

        glob.BaseDirectory.ShouldBe(baseDirectory);
        glob.MaxDepth.ShouldBe(maxDepth);
    }

    [Theory]
    [InlineData("**/appsettings*.json", "appsettings.json", true)]
    [InlineData("**/appsettings*.json", "src/Web/appsettings.Production.json", true)]
    [InlineData("**/appsettings*.json", "src/Web/settings.json", false)]
    [InlineData("*.json", "a.json", true)]
    [InlineData("*.json", "dir/a.json", false)]
    [InlineData("*.json", ".hidden.json", true)]
    [InlineData("config/*/app.json", "prod/app.json", true)]
    [InlineData("config/*/app.json", "prod/eu/app.json", false)]
    [InlineData("config/**/app.json", "app.json", true)]
    [InlineData("config/**/app.json", "prod/eu/app.json", true)]
    [InlineData("app?.json", "app1.json", true)]
    [InlineData("app?.json", "app10.json", false)]
    [InlineData("a[12]/*.json", "a1/x.json", true)]
    [InlineData("a[12]/*.json", "a3/x.json", false)]
    [InlineData("config/*.json", "nested\\deeper.json", false)]
    public void Matches_paths_below_the_directory_with_git_wildmatch_rules(string pattern, string relativePath, bool expected)
    {
        PathGlob.Parse(pattern, ignoreCase: false).IsMatch(relativePath).ShouldBe(expected);
    }

    [Fact]
    public void Ignores_case_only_when_asked()
    {
        PathGlob.Parse("*.JSON", ignoreCase: true).IsMatch("AppSettings.json").ShouldBeTrue();
        PathGlob.Parse("*.JSON", ignoreCase: false).IsMatch("AppSettings.json").ShouldBeFalse();
    }

    [Fact]
    public void A_path_without_wildcards_is_not_a_glob()
    {
        Should.Throw<ArgumentException>(() => PathGlob.Parse("appsettings.json", ignoreCase: false))
            .Message.ShouldStartWith("'appsettings.json' has no * or ?, so it is a path, not a glob.");
        Should.Throw<ArgumentNullException>(() => PathGlob.Parse(null!, ignoreCase: false));
        Should.Throw<ArgumentNullException>(() => PathGlob.IsGlob(null!));
        Should.Throw<ArgumentNullException>(() => PathGlob.Parse("*", ignoreCase: false).IsMatch(null!));
    }
}
