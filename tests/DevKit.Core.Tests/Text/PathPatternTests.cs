using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class PathPatternTests
{
    [Theory]
    [InlineData("appsettings.json", "appsettings.json", null)]
    [InlineData("src/Api/appsettings.json", "src/Api/appsettings.json", null)]
    [InlineData(@"src\Api\appsettings.json", "src/Api/appsettings.json", null)]
    [InlineData("./src/appsettings.json", "src/appsettings.json", null)]
    [InlineData("**/appsettings*.json", "", "**/appsettings*.json")]
    [InlineData("*.json", "", "*.json")]
    [InlineData("./*.json", "", "*.json")]
    [InlineData("src/**/appsettings*.json", "src", "**/appsettings*.json")]
    [InlineData(@"src\**\appsettings.?*.json", "src", "**/appsettings.?*.json")]
    [InlineData("src/*/config/[ab].json", "src", "*/config/[ab].json")]
    [InlineData("../shared/**/*.json", "../shared", "**/*.json")]
    [InlineData("/etc/app/*.json", "/etc/app", "*.json")]
    [InlineData("/*.json", "/", "*.json")]
    [InlineData("C:/*.json", "C:/", "*.json")] // "C:" alone is the current directory of drive C
    [InlineData("pages/[id].json", "pages/[id].json", null)] // brackets alone do not make a glob
    [InlineData("pages/[id]/*.json", "pages", "[id]/*.json")]
    [InlineData(@"C:\repo\src\**\*.json", "C:/repo/src", "**/*.json")]
    [InlineData(@"\\server\share\*.json", "//server/share", "*.json")]
    public void A_pattern_splits_into_the_path_without_wildcards_and_the_glob(string text, string basePath, string? glob)
    {
        var pattern = PathPattern.Parse(text);

        pattern.Text.ShouldBe(text);
        pattern.BasePath.ShouldBe(basePath);
        pattern.Glob.ShouldBe(glob);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_pattern_is_rejected(string text)
    {
        Should.Throw<ArgumentException>(() => PathPattern.Parse(text)).Message.ShouldStartWith("A file pattern cannot be empty.");
    }

    [Theory]
    [InlineData("**/appsettings*.json", "appsettings.json", true)]
    [InlineData("**/appsettings*.json", "src/Api/appsettings.Development.json", true)]
    [InlineData("**/appsettings*.json", "src/Api/AppSettings.JSON", true)] // case is ignored everywhere
    [InlineData("**/appsettings*.json", "src/Api/appsettings.json.bak", false)]
    [InlineData("*.json", "appsettings.json", true)]
    [InlineData("*.json", "src/appsettings.json", false)] // * stays within one name
    [InlineData("*/appsettings.json", "src/appsettings.json", true)]
    [InlineData("*/appsettings.json", "src/Api/appsettings.json", false)]
    [InlineData("**/config/*.json", "config/a.json", true)]
    [InlineData("**/config/*.json", "a/b/config/a.json", true)]
    [InlineData("appsettings.?*.json", "appsettings.Production.json", true)]
    [InlineData("appsettings.?*.json", "appsettings.json", false)]
    [InlineData("[ab]*.json", "b.json", true)]
    [InlineData("[ab]*.json", "c.json", false)]
    [InlineData("**", "any/where/file.txt", true)]
    public void Files_match_the_glob_relative_to_the_base_path(string glob, string path, bool expected)
    {
        PathPattern.Parse(glob).IsMatch(path).ShouldBe(expected);
    }

    [Fact]
    public void A_plain_path_matches_nothing_below_it()
    {
        var pattern = PathPattern.Parse("src/appsettings.json");

        pattern.IsMatch("appsettings.json").ShouldBeFalse();
        pattern.CanMatchBelow("src").ShouldBeFalse();
    }

    [Theory]
    [InlineData("**/appsettings.json", "a/b/c", true)]
    [InlineData("*.json", "src", false)]
    [InlineData("*/appsettings.json", "src", true)]
    [InlineData("*/appsettings.json", "src/Api", false)]
    [InlineData("*/config/appsettings.json", "src", true)]
    [InlineData("*/config/appsettings.json", "src/config", true)]
    [InlineData("*/config/appsettings.json", "SRC/CONFIG", true)]
    [InlineData("*/config/appsettings.json", "src/other", false)]
    [InlineData("*/config/appsettings.json", "src/config/bin", false)]
    [InlineData("*/**/appsettings.json", "src/a/b/c", true)]
    [InlineData("[st]*/**/appsettings.json", "docs/a", false)]
    [InlineData("**", "a/b", true)]
    public void Only_directories_that_could_hold_a_match_are_worth_entering(string glob, string directory, bool expected)
    {
        PathPattern.Parse(glob).CanMatchBelow(directory).ShouldBe(expected);
    }
}
