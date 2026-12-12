using System.CommandLine;

namespace DevKit.Cli.Tests;

/// <summary>Snapshots of the help text, so any change to the command surface shows up in review.</summary>
public sealed class HelpTests
{
    /// <summary>Gets "devkit" and every command path in the real command tree, such as "json format".</summary>
    public static TheoryData<string> CommandPaths()
    {
        var data = new TheoryData<string> { "devkit" };
        foreach (var path in Walk(DevKitApp.BuildRootCommand(CliHarness.CreateConsole()), prefix: null))
        {
            data.Add(path);
        }

        return data;

        static IEnumerable<string> Walk(Command command, string? prefix)
        {
            foreach (var subcommand in command.Subcommands)
            {
                var path = prefix is null ? subcommand.Name : $"{prefix} {subcommand.Name}";
                yield return path;
                foreach (var nested in Walk(subcommand, path))
                {
                    yield return nested;
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(CommandPaths))]
    public async Task Help_text_matches_the_snapshot(string command)
    {
        string[] args = command == "devkit" ? ["--help"] : [.. command.Split(' '), "--help"];

        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        Snapshot.Match(SnapshotName(command), result.Stdout);
    }

    [Fact]
    public void Every_snapshot_belongs_to_a_command()
    {
        var expected = CommandPaths().Select(row => SnapshotName(row.Data)).Order(StringComparer.Ordinal);

        Snapshot.VerifiedNames().Order(StringComparer.Ordinal).ShouldBe(expected);
    }

    private static string SnapshotName(string command) => $"help-{command.Replace(' ', '-')}";

    [Fact]
    public async Task No_arguments_prints_help_and_returns_the_usage_exit_code()
    {
        var result = await CliHarness.RunAsync();

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldContain("Usage:");
        result.Stdout.ShouldContain("replace <find> <replacement>");
    }

    [Theory]
    [InlineData(new[] { "frobnicate" }, "Unrecognized command or argument 'frobnicate'.", "devkit")]
    [InlineData(new[] { "json" }, "Required command was not provided.", "devkit json")]
    [InlineData(new[] { "json", "format", "a.json", "b.json" }, "Unrecognized command or argument 'b.json'.", "devkit json format")]
    [InlineData(new[] { "json", "format", "--indent", "17" }, "--indent must be between 0 and 16.", "devkit json format")]
    [InlineData(new[] { "csv", "stats", "-d", "ab" }, "'ab' is not a valid delimiter", "devkit csv stats")]
    [InlineData(new[] { "hash", "compute", "-a", "crc32" }, "Argument 'crc32' not recognized.", "devkit hash compute")]
    public async Task Usage_errors_go_to_stderr_with_exit_code_2(string[] args, string error, string helpCommand)
    {
        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldContain(error);
        result.Stderr.ShouldEndWith($"Run '{helpCommand} --help' for usage.\n");
    }

    [Fact]
    public async Task Version_prints_the_informational_version()
    {
        var result = await CliHarness.RunAsync("--version");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task At_signs_are_plain_text_not_response_files()
    {
        var result = await CliHarness.RunWithInputAsync("mail @owner", "replace", "@owner", "@team");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("mail @team");
    }
}
