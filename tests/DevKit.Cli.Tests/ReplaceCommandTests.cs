using System.Runtime.Versioning;
using System.Text;

namespace DevKit.Cli.Tests;

public sealed class ReplaceCommandTests
{
    [Fact]
    public async Task Filters_stdin_to_stdout()
    {
        var result = await CliHarness.RunWithInputAsync("color: red; colour: red;", "replace", "red", "blue");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("color: blue; colour: blue;");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Regex_mode_supports_groups_and_ignore_case()
    {
        var result = await CliHarness.RunWithInputAsync(
            "Version 1.2 and version 3.4", "replace", @"version (\d+)\.(\d+)", "v$1-$2", "--regex", "-i");

        result.Stdout.ShouldBe("v1-2 and v3-4");
    }

    [Fact]
    public async Task Empty_search_text_is_a_usage_error_not_a_hang()
    {
        var result = await CliHarness.RunWithInputAsync("abc", "replace", "", "x");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: The search text must not be empty.\n");
    }

    [Fact]
    public async Task Invalid_regex_is_a_usage_error_not_a_crash()
    {
        var result = await CliHarness.RunWithInputAsync("abc", "replace", "(unclosed", "x", "--regex");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: Not a valid regular expression: Invalid pattern '(unclosed'");
    }

    [Fact]
    public async Task A_file_is_only_listed_without_apply()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("notes.txt", "first TODO\nnothing here\nTODO again TODO\n");

        var result = await CliHarness.RunAsync("replace", "TODO", "DONE", file);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            $"{file}\n" +
            "  1: first TODO\n" +
            "  3: TODO again TODO\n" +
            "Found 3 matches in 1 file. Dry run: nothing was written; add --apply to make the changes.\n");
        temp.Read("notes.txt").ShouldBe("first TODO\nnothing here\nTODO again TODO\n");
    }

    [Fact]
    public async Task Apply_rewrites_a_file_and_keeps_its_bom_and_crlf_line_endings()
    {
        using var temp = new TempDirectory();
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("naïve TODO\r\nline TODO\r\n")];
        var file = temp.WriteBytes("bom.txt", original);

        var result = await CliHarness.RunAsync("replace", "TODO", "DONE", file, "--apply");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldEndWith("Replaced 2 matches in 1 file.\n");
        File.ReadAllBytes(file).ShouldBe([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("naïve DONE\r\nline DONE\r\n")]);
    }

    [Fact]
    public async Task Apply_keeps_utf16_files_in_utf16()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteBytes("wide.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("key=old")]);

        await CliHarness.RunAsync("replace", "old", "new", file, "--apply");

        File.ReadAllBytes(file).ShouldBe([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("key=new")]);
    }

    [Fact]
    public async Task Apply_replaces_files_without_leaving_temporary_files_behind()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "x\n");
        temp.Write("sub/b.txt", "x x\n");

        var result = await CliHarness.RunAsync("replace", "x", "y", temp.Root, "--apply");

        result.ExitCode.ShouldBe(0);
        temp.Read("a.txt").ShouldBe("y\n");
        temp.Read("sub/b.txt").ShouldBe("y y\n");
        Directory.GetFiles(temp.Root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(temp.Root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ShouldBe(["a.txt", "sub/b.txt"]);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Apply_keeps_the_file_mode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        using var temp = new TempDirectory();
        var script = temp.Write("run.sh", "echo old\n");
        const UnixFileMode Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(script, Mode);

        var result = await CliHarness.RunAsync("replace", "old", "new", script, "--apply");

        result.ExitCode.ShouldBe(0);
        temp.Read("run.sh").ShouldBe("echo new\n");
        File.GetUnixFileMode(script).ShouldBe(Mode);
    }

    [Fact]
    public async Task Apply_through_a_symbolic_link_changes_the_target_and_keeps_the_link()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links needs extra privileges on Windows.");
        using var temp = new TempDirectory();
        var target = temp.Write("real.txt", "old\n");
        var link = temp.PathOf("link.txt");
        File.CreateSymbolicLink(link, target);

        var result = await CliHarness.RunAsync("replace", "old", "new", link, "--apply");

        result.ExitCode.ShouldBe(0);
        temp.Read("real.txt").ShouldBe("new\n");
        new FileInfo(link).LinkTarget.ShouldBe(target);
    }

    [Fact]
    public async Task Apply_refuses_a_read_only_file()
    {
        Assert.SkipWhen(
            Environment.IsPrivilegedProcess && !OperatingSystem.IsWindows(), "root may write to read-only files.");
        using var temp = new TempDirectory();
        var file = temp.Write("locked.txt", "old\n");
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            var result = await CliHarness.RunAsync("replace", "old", "new", file, "--apply");

            result.ExitCode.ShouldBe(3);
            result.Stderr.ShouldStartWith("error: ");
            temp.Read("locked.txt").ShouldBe("old\n");
            Directory.GetFiles(temp.Root).Length.ShouldBe(1);
        }
        finally
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public async Task Output_writes_the_result_elsewhere_and_leaves_the_input_alone()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("in.txt", "a-a-a");
        var output = temp.PathOf("out.txt");

        var result = await CliHarness.RunAsync("replace", "a", "b", file, "-o", output);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"3 matches replaced; result written to {output}.\n");
        temp.Read("in.txt").ShouldBe("a-a-a");
        File.ReadAllText(output).ShouldBe("b-b-b");
    }

    [Fact]
    public async Task A_directory_walk_skips_vcs_build_output_binary_and_excluded_files()
    {
        using var temp = new TempDirectory();
        temp.Write("src/App.cs", "var name = \"OldName\";\n");
        temp.Write("src/Gen/Generated.cs", "OldName\n");
        temp.Write("README.md", "Uses OldName.\n");
        temp.Write("notes.txt", "OldName in a txt file\n");
        temp.Write(".git/config", "OldName\n");
        temp.Write("bin/Debug/App.cs", "OldName\n");
        temp.Write("obj/project.assets.json", "OldName\n");
        temp.WriteBytes("logo.png", [0x89, 0x50, 0x4E, 0x47, 0x00, .. Encoding.UTF8.GetBytes("OldName")]);
        temp.WriteBytes("legacy.cs", [.. Encoding.UTF8.GetBytes("OldName caf"), 0xE9]);

        var result = await CliHarness.RunAsync(
            "replace", "OldName", "NewName", temp.Root, "--include", "*.cs", "--include", "*.md", "--include", "*.png", "--exclude", "Gen", "--apply");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "README.md\n" +
            "  1: Uses OldName.\n" +
            "src/App.cs\n" +
            "  1: var name = \"OldName\";\n" +
            "Replaced 2 matches in 2 files.\n" +
            "Skipped 1 binary file.\n");
        result.Stderr.ShouldBe("skipped legacy.cs: not UTF-8, UTF-16 or UTF-32 text\n");
        temp.Read("src/App.cs").ShouldBe("var name = \"NewName\";\n");
        temp.Read("README.md").ShouldBe("Uses NewName.\n");
        temp.Read("src/Gen/Generated.cs").ShouldBe("OldName\n");
        temp.Read("notes.txt").ShouldBe("OldName in a txt file\n");
        temp.Read(".git/config").ShouldBe("OldName\n");
        temp.Read("bin/Debug/App.cs").ShouldBe("OldName\n");
        temp.Read("obj/project.assets.json").ShouldBe("OldName\n");
    }

    [Fact]
    public async Task A_directory_dry_run_changes_nothing()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "x\n");
        temp.Write("sub/b.txt", "x x\n");

        var result = await CliHarness.RunAsync("replace", "x", "y", temp.Root);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldEndWith("Found 3 matches in 2 files. Dry run: nothing was written; add --apply to make the changes.\n");
        temp.Read("a.txt").ShouldBe("x\n");
        temp.Read("sub/b.txt").ShouldBe("x x\n");
    }

    [Fact]
    public async Task No_matches_is_still_success()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "nothing");

        var result = await CliHarness.RunAsync("replace", "zzz", "y", temp.Root);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("No matches.\n");
    }

    [Fact]
    public async Task Long_lines_are_truncated_in_the_listing()
    {
        var line = "match " + new string('x', 300);
        using var temp = new TempDirectory();
        var file = temp.Write("long.txt", line);

        var result = await CliHarness.RunAsync("replace", "match", "m", file);

        result.Stdout.ShouldContain($"  1: {line[..200]}...\n");
    }

    [Fact]
    public async Task An_explicit_binary_file_is_refused()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteBytes("image.bin", [0x00, 0x01, 0x02]);

        var result = await CliHarness.RunAsync("replace", "a", "b", file, "--apply");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe($"error: {file} was not changed: binary file.\n");
    }

    [Theory]
    [InlineData(new[] { "--include", "*.cs" }, "error: --include, --exclude and --gitignore apply only when the path is a directory.\n")]
    [InlineData(new[] { "--gitignore" }, "error: --include, --exclude and --gitignore apply only when the path is a directory.\n")]
    [InlineData(new[] { "--apply" }, "error: --apply needs a file or directory; standard input always goes to standard output.\n")]
    public async Task Stdin_mode_rejects_options_that_need_files(string[] options, string error)
    {
        var result = await CliHarness.RunAsync(["replace", "a", "b", "-", .. options], Encoding.UTF8.GetBytes("a"));

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe(error);
    }

    [Fact]
    public async Task Output_with_a_directory_is_a_usage_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunAsync("replace", "a", "b", temp.Root, "-o", temp.PathOf("out.txt"));

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: --output works with standard input or a single file, not a directory.\n");
    }

    [Fact]
    public async Task Apply_and_output_together_is_a_usage_error()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("a.txt", "a");

        var result = await CliHarness.RunAsync("replace", "a", "b", file, "--apply", "-o", temp.PathOf("out.txt"));

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: use either --apply (change the file) or --output (write elsewhere), not both.\n");
    }

    [Fact]
    public async Task A_missing_path_is_an_io_error()
    {
        using var temp = new TempDirectory();

        var result = await CliHarness.RunAsync("replace", "a", "b", temp.PathOf("missing"));

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: No such file or directory: ");
    }

    [Fact]
    public async Task Cancellation_stops_a_directory_walk_with_exit_code_130()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "x");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await CliHarness.RunAsync(["replace", "x", "y", temp.Root, "--apply"], stdin: null, cancelled.Token);

        result.ExitCode.ShouldBe(130);
        result.Stderr.ShouldBe("error: cancelled\n");
        temp.Read("a.txt").ShouldBe("x");
    }
}
