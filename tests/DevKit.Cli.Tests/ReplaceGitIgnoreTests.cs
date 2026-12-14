using System.Runtime.Versioning;
using System.Text;

namespace DevKit.Cli.Tests;

/// <summary><c>devkit replace --gitignore</c>. Most trees get a <c>.git</c> directory so that they are the top of a work tree.</summary>
public sealed class ReplaceGitIgnoreTests
{
    private const string DryRun = "Dry run: nothing was written; add --apply to make the changes.\n";

    private static TempDirectory Repository()
    {
        var temp = new TempDirectory();
        temp.Write(".git/HEAD", "ref: refs/heads/main OldName\n");
        return temp;
    }

    [Fact]
    public async Task Skips_what_root_and_nested_gitignore_files_exclude()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "# build output\n\nbuild/\n*.log\n!keep.log\n/secret.txt\n");
        temp.Write("app.txt", "OldName\n");
        temp.Write("build/out.txt", "OldName\n");
        temp.Write("debug.log", "OldName\n");
        temp.Write("keep.log", "OldName\n");
        temp.Write("secret.txt", "OldName\n");
        temp.Write("src/.gitignore", "generated/\n");
        temp.Write("src/main.txt", "OldName\n");
        temp.Write("src/secret.txt", "OldName\n");
        temp.Write("src/generated/gen.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "app.txt\n  1: OldName\n" +
            "keep.log\n  1: OldName\n" +
            "src/main.txt\n  1: OldName\n" +
            "src/secret.txt\n  1: OldName\n" +
            "Found 4 matches in 4 files. " + DryRun);
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_the_option_gitignore_files_are_not_read()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.log\nbuild/\n");
        temp.Write("debug.log", "OldName\n");
        temp.Write("build/out.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root);

        result.Stdout.ShouldBe(
            "debug.log\n  1: OldName\n" +
            "build/out.txt\n  1: OldName\n" +
            "Found 2 matches in 2 files. " + DryRun);
    }

    [Fact]
    public async Task Apply_leaves_ignored_files_untouched()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "dist/\n*.min.js\n");
        temp.Write("app.js", "OldName();\n");
        temp.Write("app.min.js", "OldName();\n");
        temp.Write("dist/app.js", "OldName();\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore", "--apply");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldEndWith("Replaced 1 match in 1 file.\n");
        temp.Read("app.js").ShouldBe("NewName();\n");
        temp.Read("app.min.js").ShouldBe("OldName();\n");
        temp.Read("dist/app.js").ShouldBe("OldName();\n");
        temp.Read(".git/HEAD").ShouldBe("ref: refs/heads/main OldName\n");
    }

    [Fact]
    public async Task A_deeper_gitignore_re_includes_but_an_ignored_directory_stays_ignored()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.log\nvendor/\n!vendor/keep.txt\n");
        temp.Write("trace.log", "OldName\n");
        temp.Write("sub/.gitignore", "!trace.log\n");
        temp.Write("sub/trace.log", "OldName\n");
        temp.Write("sub/other.log", "OldName\n");
        temp.Write("vendor/keep.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.Stdout.ShouldBe("sub/trace.log\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Gitignore_files_above_the_directory_apply_up_to_the_top_of_the_work_tree()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.tmp\n/src/generated/\n");
        temp.Write("src/.gitignore", "!keep.tmp\n");
        temp.Write("src/app.txt", "OldName\n");
        temp.Write("src/cache.tmp", "OldName\n");
        temp.Write("src/keep.tmp", "OldName\n");
        temp.Write("src/generated/gen.txt", "OldName\n");
        temp.Write("src/lib/generated/gen.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("src"), "--gitignore");

        result.Stdout.ShouldBe(
            "app.txt\n  1: OldName\n" +
            "keep.tmp\n  1: OldName\n" +
            "lib/generated/gen.txt\n  1: OldName\n" +
            "Found 3 matches in 3 files. " + DryRun);
    }

    [Fact]
    public async Task Outside_a_work_tree_only_the_gitignore_files_inside_the_directory_apply()
    {
        using var temp = new TempDirectory();
        Assert.SkipWhen(HasGitAbove(temp.Root), "The temporary directory is inside a git work tree.");
        temp.Write(".gitignore", "*.txt\n");
        temp.Write("sub/.gitignore", "*.log\n");
        temp.Write("sub/a.txt", "OldName\n");
        temp.Write("sub/b.log", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("sub"), "--gitignore");

        result.Stdout.ShouldBe("a.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task The_named_directory_is_searched_even_if_a_parent_gitignore_ignores_it()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "out/\n*.bak\n");
        temp.Write("out/report.txt", "OldName\n");
        temp.Write("out/report.bak", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("out"), "--gitignore");

        result.Stdout.ShouldBe("report.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task A_dot_git_file_is_skipped_like_the_dot_git_directory()
    {
        using var temp = new TempDirectory();
        temp.Write(".git", "gitdir: ../OldName/.git/worktrees/x\n");
        temp.Write("vendor/lib/.git", "gitdir: ../../.git/modules/OldName\n");
        temp.Write("vendor/lib/a.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.Stdout.ShouldBe("vendor/lib/a.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task A_nested_repository_follows_only_its_own_gitignore_files_like_git_run_inside_it()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.txt\n");
        temp.Write("notes.txt", "OldName\n");
        temp.Write("vendor/lib/.git", "gitdir: ../../.git/modules/lib\n");
        temp.Write("vendor/lib/.gitignore", "*.md\n");
        temp.Write("vendor/lib/a.txt", "OldName\n");
        temp.Write("vendor/lib/b.md", "OldName\n");
        temp.Write("vendor/lib/src/c.txt", "OldName\n");

        var fromTop = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");
        var fromInside = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("vendor/lib/src"), "--gitignore");

        fromTop.Stdout.ShouldBe(
            "vendor/lib/a.txt\n  1: OldName\n" +
            "vendor/lib/src/c.txt\n  1: OldName\n" +
            "Found 2 matches in 2 files. " + DryRun);
        fromInside.Stdout.ShouldBe("c.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Build_output_directories_stay_skipped_even_if_a_gitignore_re_includes_them()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "!bin/\n!obj/\n!node_modules/\n");
        temp.Write("bin/a.txt", "OldName\n");
        temp.Write("obj/b.txt", "OldName\n");
        temp.Write("web/node_modules/c.txt", "OldName\n");
        temp.Write("src/d.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.Stdout.ShouldBe("src/d.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Reads_a_gitignore_with_a_bom_and_crlf_line_endings()
    {
        using var temp = Repository();
        temp.WriteBytes(".gitignore", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("*.log\r\nbuild/\r\n")]);
        temp.Write("a.log", "OldName\n");
        temp.Write("build/b.txt", "OldName\n");
        temp.Write("c.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.Stdout.ShouldBe("c.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Works_together_with_include_and_exclude()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.g.cs\n");
        temp.Write("src/App.cs", "OldName\n");
        temp.Write("src/App.g.cs", "OldName\n");
        temp.Write("src/notes.md", "OldName\n");
        temp.Write("docs/Sample.cs", "OldName\n");

        var result = await CliHarness.RunAsync(
            "replace", "OldName", "NewName", temp.Root, "--gitignore", "--include", "*.cs", "--exclude", "docs");

        result.Stdout.ShouldBe("src/App.cs\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Patterns_ignore_case_on_windows_and_macos_like_git()
    {
        using var temp = Repository();
        temp.Write(".gitignore", "*.LOG\n");
        temp.Write("app.log", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");

        result.Stdout.ShouldBe(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? "No matches.\n"
            : "app.log\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task A_directory_whose_gitignore_cannot_be_read_is_reported_and_skipped()
    {
        using var temp = Repository();
        temp.Write("a.txt", "OldName\n");
        temp.Write("locked/b.txt", "OldName\n");
        var gitIgnore = temp.Write("locked/.gitignore", "*.log\n");
        temp.Write("z/c.txt", "OldName\n");

        CliResult result;
        using (new FileStream(gitIgnore, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore", "--apply");
        }

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: cannot read locked/.gitignore, so locked was skipped: ");
        result.Stdout.ShouldBe("a.txt\n  1: OldName\nz/c.txt\n  1: OldName\nReplaced 2 matches in 2 files.\n");
        temp.Read("locked/b.txt").ShouldBe("OldName\n");
    }

    [Fact]
    public async Task An_unreadable_gitignore_in_the_directory_itself_skips_everything()
    {
        using var temp = Repository();
        var gitIgnore = temp.Write(".gitignore", "*.log\n");
        temp.Write("a.txt", "OldName\n");

        CliResult result;
        using (new FileStream(gitIgnore, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.Root, "--gitignore");
        }

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: cannot read .gitignore, so . was skipped: ");
        result.Stdout.ShouldBe("No matches.\n");
    }

    [Fact]
    public async Task An_unreadable_gitignore_above_the_directory_stops_before_any_change()
    {
        using var temp = Repository();
        var gitIgnore = temp.Write(".gitignore", "*.log\n");
        temp.Write("src/a.txt", "OldName\n");

        CliResult result;
        using (new FileStream(gitIgnore, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("src"), "--gitignore", "--apply");
        }

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: ");
        result.Stdout.ShouldBeEmpty();
        temp.Read("src/a.txt").ShouldBe("OldName\n");
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task A_gitignore_that_is_a_symbolic_link_is_not_read_like_git()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links needs extra privileges on Windows.");
        using var temp = Repository();
        temp.Write("patterns.txt", "*.txt\n");
        temp.Write("sub/a.txt", "OldName\n");
        File.CreateSymbolicLink(temp.PathOf("sub/.gitignore"), temp.PathOf("patterns.txt"));

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", temp.PathOf("sub"), "--gitignore");

        result.Stdout.ShouldBe("a.txt\n  1: OldName\nFound 1 match in 1 file. " + DryRun);
    }

    [Fact]
    public async Task Gitignore_with_a_single_file_is_a_usage_error()
    {
        using var temp = Repository();
        var file = temp.Write("a.txt", "OldName\n");

        var result = await CliHarness.RunAsync("replace", "OldName", "NewName", file, "--gitignore");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: --include, --exclude and --gitignore apply only when the path is a directory.\n");
        temp.Read("a.txt").ShouldBe("OldName\n");
    }

    private static bool HasGitAbove(string path)
    {
        for (var directory = Directory.GetParent(path); directory is not null; directory = directory.Parent)
        {
            if (Path.Exists(Path.Combine(directory.FullName, ".git")))
            {
                return true;
            }
        }

        return false;
    }
}
