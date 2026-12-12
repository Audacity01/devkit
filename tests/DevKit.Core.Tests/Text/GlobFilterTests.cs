using DevKit.Core.Text;

namespace DevKit.Core.Tests.Text;

public sealed class GlobFilterTests
{
    [Theory]
    [InlineData("Program.cs", true)]
    [InlineData("src/App/Program.cs", true)]
    [InlineData("src\\App\\Program.CS", true)]
    [InlineData("README.md", false)]
    public void Name_globs_match_at_any_depth(string path, bool expected)
    {
        new GlobFilter(["*.cs"], []).IsMatch(path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("src/a.cs", true)]
    [InlineData("src/deep/a.cs", true)]
    [InlineData("tests/a.cs", false)]
    [InlineData("a.cs", false)]
    public void Path_globs_are_anchored_at_the_root(string path, bool expected)
    {
        new GlobFilter(["./src/**/*.cs"], []).IsMatch(path).ShouldBe(expected);
    }

    [Fact]
    public void Without_include_globs_everything_is_included()
    {
        var filter = new GlobFilter([], []);

        filter.IsMatch("any/file.bin").ShouldBeTrue();
        filter.IsMatch("top.txt").ShouldBeTrue();
    }

    [Theory]
    [InlineData("src/a.cs", true)]
    [InlineData("src/a.Designer.cs", false)]
    [InlineData("src/generated/b.cs", false)]
    [InlineData("docs/a.md", true)]
    public void Excludes_win_over_includes(string path, bool expected)
    {
        var filter = new GlobFilter(["*.cs", "*.md"], ["*.Designer.cs", "generated"]);

        filter.IsMatch(path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("src", true)]
    [InlineData(".git", false)]
    [InlineData("src/bin", false)]
    [InlineData("web/node_modules", false)]
    [InlineData("OBJ", false)]
    [InlineData("src/generated", false)]
    [InlineData("vendor", false)]
    [InlineData("src/vendor", true)]
    public void Skips_build_output_vcs_and_excluded_directories(string directory, bool expected)
    {
        var filter = new GlobFilter([], ["generated", "/vendor/"]);

        filter.ShouldEnterDirectory(directory).ShouldBe(expected);
    }

    [Fact]
    public void Blank_patterns_are_ignored()
    {
        var filter = new GlobFilter(["  ", "./"], [""]);

        filter.IsMatch("x/y.txt").ShouldBeTrue();
        filter.ShouldEnterDirectory("x").ShouldBeTrue();
    }

    [Fact]
    public void Always_excluded_directories_are_listed()
    {
        GlobFilter.AlwaysExcludedDirectories.ShouldBe([".git", ".hg", ".svn", "bin", "obj", "node_modules"], ignoreOrder: true);
    }
}
