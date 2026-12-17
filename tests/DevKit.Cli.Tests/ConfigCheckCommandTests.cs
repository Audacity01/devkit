using System.Text.Json;

namespace DevKit.Cli.Tests;

/// <summary><c>devkit config check</c>: finding the files, the checks, the four output formats and the exit codes.</summary>
public sealed class ConfigCheckCommandTests
{
    private const string Base = """
        {
          // shared by every environment
          "Logging": { "LogLevel": { "Default": "Information" } },
          "ConnectionStrings": { "Default": "" },
          "ApiKey": "base-secret-value",
        }
        """;

    private const string Production = """
        {
          "Loging": { "LogLevel": { "Default": "Warning" } },
          "ConnectionStrings": { "Default": "Server=prod;Password=hunter2" },
          "apikey": "prod-secret-value",
          "ApiKey": "other-secret-value"
        }
        """;

    private const string NotInBase =
        "if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.";

    private static readonly string[] s_secrets = ["base-secret-value", "hunter2", "prod-secret-value", "other-secret-value"];

    [Fact]
    public async Task A_recursive_glob_checks_every_matching_file_and_exits_with_0_when_all_are_valid()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", Base);
        temp.Write("src/Api/appsettings.json", Base);
        temp.Write("src/Api/appsettings.Development.json", "{\"Logging\": {\"LogLevel\": {\"Default\": \"Debug\"}}}");
        temp.Write("src/Api/Properties/launchSettings.json", "{\"profiles\": {},} // JSONC");
        temp.Write("src/Api/notes.txt", "not JSON");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/appsettings*.json", "**/launchSettings.json");

        result.ExitCode.ShouldBe(0, result.Stderr);
        result.Stdout.ShouldBe("Checked 4 files: no problems found.\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Problems_are_listed_by_path_with_line_column_and_rule_and_exit_with_1()
    {
        using var temp = new TempDirectory();
        temp.Write("src/Api/appsettings.json", Base);
        temp.Write("src/Api/appsettings.Production.json", Production);
        temp.Write("src/Worker/appsettings.json", "{\"a\": tru}");
        temp.Write("src/Worker/settings.json", "{\"a\": 1, \"a\": 2}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/**/*.json");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(
            "src/Api/appsettings.Production.json:5:3: duplicate-key: A duplicate key 'ApiKey' was found; it is already set at line 4 as 'apikey' (keys ignore case).\n"
            + "src/Worker/appsettings.json:1:10: invalid-json: 'tru}' is an invalid JSON literal. Expected the literal 'true'.\n"
            + "src/Worker/settings.json:1:10: duplicate-key: The property $.a is set more than once in its object; it is first set at line 1. Most JSON readers keep only the last value.\n"
            + "Checked 4 files: 3 problems in 3 files.\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Build_output_and_version_control_directories_are_never_searched()
    {
        using var temp = new TempDirectory();
        temp.Write("src/appsettings.json", "{}");
        foreach (var directory in new[] { "src/bin/Debug", "src/obj", "node_modules/pkg", ".git" })
        {
            temp.Write($"{directory}/appsettings.json", "{ broken");
        }

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/appsettings.json");

        result.ExitCode.ShouldBe(0, result.Stdout);
        result.Stdout.ShouldBe("Checked 1 file: no problems found.\n");
    }

    [Fact]
    public async Task A_directory_named_before_the_first_wildcard_is_searched_even_if_it_is_build_output()
    {
        using var temp = new TempDirectory();
        temp.Write("src/bin/Release/appsettings.json", "{}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/bin/**/appsettings.json");

        result.ExitCode.ShouldBe(0, result.Stderr);
        result.Stdout.ShouldBe("Checked 1 file: no problems found.\n");
    }

    [Fact]
    public async Task Gitignore_skips_ignored_files_but_a_plain_path_is_always_checked()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.PathOf(".git"));
        temp.Write(".gitignore", "publish/\n*.local.json\n");
        temp.Write("src/appsettings.json", "{}");
        temp.Write("src/appsettings.local.json", "{ broken");
        temp.Write("publish/appsettings.json", "{ broken");

        var ignored = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/*.json", "--gitignore");
        var named = await CliHarness.RunInAsync(temp.Root, "config", "check", "publish/appsettings.json", "--gitignore");
        var all = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/*.json");

        ignored.ExitCode.ShouldBe(0, ignored.Stdout);
        ignored.Stdout.ShouldBe("Checked 1 file: no problems found.\n");
        named.ExitCode.ShouldBe(1);
        named.Stdout.ShouldEndWith("Checked 1 file: 1 problem in 1 file.\n");
        all.ExitCode.ShouldBe(1);
        all.Stdout.ShouldEndWith("Checked 3 files: 2 problems in 2 files.\n");
    }

    [Fact]
    public async Task An_unreadable_gitignore_skips_its_directory_and_the_exit_code_is_3()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.PathOf(".git"));
        temp.Write("src/appsettings.json", "{}");
        temp.Write("src/locked/appsettings.json", "{ broken");
        var gitIgnore = temp.Write("src/locked/.gitignore", "*.log\n");

        CliResult result;
        using (new FileStream(gitIgnore, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/appsettings.json", "--gitignore");
        }

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: cannot read src/locked/.gitignore, so src/locked was skipped: ");
        result.Stdout.ShouldBe("Checked 1 file: no problems found.\n");
    }

    [Fact]
    public async Task A_file_selected_by_several_patterns_is_checked_once()
    {
        using var temp = new TempDirectory();
        temp.Write("src/appsettings.json", "{\"a\": 1, \"A\": 2}");

        var result = await CliHarness.RunInAsync(
            temp.Root, "config", "check", "**/appsettings.json", "src/appsettings*.json", "./src/appsettings.json", temp.PathOf("src/appsettings.json"));

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldEndWith("Checked 1 file: 1 problem in 1 file.\n");
    }

    [Fact]
    public async Task Paths_are_shown_relative_to_the_current_directory()
    {
        using var temp = new TempDirectory();
        temp.Write("shared/appsettings.json", "[]");
        Directory.CreateDirectory(temp.PathOf("app"));

        var result = await CliHarness.RunInAsync(temp.PathOf("app"), "config", "check", "../shared/*.json");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldStartWith("../shared/appsettings.json:1:1: not-an-object: ");
    }

    [Fact]
    public async Task Patterns_that_match_nothing_fail_with_exit_code_3_and_nothing_is_checked()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", "{ broken");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "appsettings.json", "src/**/*.json", "missing.json");

        result.ExitCode.ShouldBe(3);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: No file matches 'src/**/*.json'.\nerror: No such file: 'missing.json'.\n");
    }

    [Fact]
    public async Task A_plain_path_to_a_directory_is_a_usage_error_that_suggests_a_glob()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.PathOf("src"));

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: 'src/' is a directory; to check the files in it, use a glob such as 'src/**/appsettings*.json'.\n");
    }

    [Theory]
    [InlineData(new[] { "config", "check" }, "Required argument 'patterns' missing for command: 'check'.")]
    [InlineData(new[] { "config", "check", "a.json", "--format", "sarif" }, "Argument 'sarif' not recognized.")]
    [InlineData(new[] { "config", "check", "" }, "a file pattern cannot be empty.")]
    public async Task Bad_arguments_are_usage_errors(string[] args, string error)
    {
        var result = await CliHarness.RunAsync(args);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldContain(error);
    }

    [Fact]
    public async Task Jsonc_reads_every_file_with_comments()
    {
        using var temp = new TempDirectory();
        temp.Write("config/settings.json", "{\"a\": 1, // one\n}");

        var strict = await CliHarness.RunInAsync(temp.Root, "config", "check", "config/*.json");
        var jsonc = await CliHarness.RunInAsync(temp.Root, "config", "check", "config/*.json", "--jsonc");

        strict.ExitCode.ShouldBe(1);
        strict.Stdout.ShouldContain("It is valid JSONC, though: --jsonc allows comments and trailing commas.");
        jsonc.ExitCode.ShouldBe(0, jsonc.Stdout);
    }

    [Fact]
    public async Task Env_layers_report_keys_the_base_file_does_not_have()
    {
        using var temp = new TempDirectory();
        temp.Write("src/Api/appsettings.json", Base);
        temp.Write("src/Api/appsettings.Production.json", Production);

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/appsettings.*.json", "--env-layers");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(
            $"src/Api/appsettings.Production.json:2:29: env-key-not-in-base: The key 'Loging:LogLevel:Default' is not in appsettings.json: {NotInBase}\n"
            + "src/Api/appsettings.Production.json:5:3: duplicate-key: A duplicate key 'ApiKey' was found; it is already set at line 4 as 'apikey' (keys ignore case).\n"
            + "Checked 2 files: 2 problems in 1 file.\n"); // appsettings.json is checked too
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_env_layers_environment_files_are_not_compared()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", "{}");
        temp.Write("appsettings.Production.json", "{\"Extra\": 1}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "*.json");

        result.ExitCode.ShouldBe(0, result.Stdout);
    }

    [Fact]
    public async Task Env_layers_note_an_environment_file_without_a_base_file()
    {
        using var temp = new TempDirectory();
        temp.Write("src/appsettings.Development.json", "{\"Extra\": 1}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/*.json", "--env-layers");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("Checked 1 file: no problems found.\n");
        result.Stderr.ShouldBe("note: src/appsettings.Development.json: no appsettings.json in the same directory, so --env-layers compared nothing.\n");
    }

    [Fact]
    public async Task Env_layers_find_the_base_file_in_any_case()
    {
        using var temp = new TempDirectory();
        temp.Write("AppSettings.json", "{\"Known\": 1}");
        temp.Write("appsettings.Staging.json", "{\"known\": 2, \"Unknown\": 3}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "appsettings.Staging.json", "--env-layers");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldStartWith("appsettings.Staging.json:1:14: env-key-not-in-base: The key 'Unknown' is not in AppSettings.json: ");
        result.Stdout.ShouldEndWith("Checked 2 files: 1 problem in 1 file.\n");
    }

    [Fact]
    public async Task Env_layers_compare_nothing_when_the_base_file_is_invalid_but_report_why()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", "[]");
        temp.Write("appsettings.Production.json", "{\"Anything\": 1}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "appsettings.Production.json", "--env-layers");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(
            "appsettings.json:1:1: not-an-object: Top-level JSON element must be an object. Instead, 'Array' was found.\n"
            + "Checked 2 files: 1 problem in 1 file.\n");
    }

    [Fact]
    public async Task Json_format_writes_one_report_object()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", Base);
        temp.Write("appsettings.Production.json", Production);

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "*.json", "--env-layers", "--format", "json");

        result.ExitCode.ShouldBe(1);
        using var report = JsonDocument.Parse(result.Stdout);
        report.RootElement.GetProperty("filesChecked").GetInt32().ShouldBe(2);
        var problems = report.RootElement.GetProperty("problems").EnumerateArray().ToList();
        problems.Select(p => (p.GetProperty("path").GetString(), p.GetProperty("line").GetInt32(), p.GetProperty("rule").GetString(), p.GetProperty("key").GetString()))
            .ShouldBe([
                ("appsettings.Production.json", 2, "env-key-not-in-base", "Loging:LogLevel:Default"),
                ("appsettings.Production.json", 5, "duplicate-key", "ApiKey"),
            ]);
    }

    [Fact]
    public async Task Github_format_writes_error_annotations()
    {
        using var temp = new TempDirectory();
        temp.Write("src/appsettings.json", "{\"a\": 1,\n\"A\": 2}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/*.json", "--format", "github");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(
            "::error file=src/appsettings.json,line=2,col=1,title=devkit config check%3A duplicate-key::A duplicate key 'A' was found; it is already set at line 1 as 'a' (keys ignore case).\n"
            + "Checked 1 file: 1 problem in 1 file.\n");
    }

    [Fact]
    public async Task Azure_pipelines_format_writes_logissue_commands()
    {
        using var temp = new TempDirectory();
        temp.Write("src/appsettings.json", "{\"a\": 1,\n\"A\": 2}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "src/*.json", "--format", "azure-pipelines");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe(
            "##vso[task.logissue type=error;sourcepath=src/appsettings.json;linenumber=2;columnnumber=1;code=duplicate-key]A duplicate key 'A' was found; it is already set at line 1 as 'a' (keys ignore case).\n"
            + "Checked 1 file: 1 problem in 1 file.\n");
    }

    [Theory]
    [InlineData("text")]
    [InlineData("json")]
    [InlineData("github")]
    [InlineData("azure-pipelines")]
    public async Task Values_are_never_printed_in_any_format(string format)
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", Base);
        temp.Write("appsettings.Production.json", Production);
        temp.Write("appsettings.Staging.json", "{\"ApiKey\": \"hunter2\", \"Bad\": tru}");
        temp.Write("appsettings.Testing.json", "{\"Bad\": fals, \"ApiKey\": \"prod-secret-value\"}"); // a value after the error
        temp.Write("secrets.json", "{\"Token\": \"prod-secret-value\", \"Token\": \"other-secret-value\"}");

        var result = await CliHarness.RunInAsync(temp.Root, "config", "check", "*.json", "--env-layers", "--format", format);

        result.ExitCode.ShouldBe(1);
        foreach (var secret in s_secrets)
        {
            result.Stdout.ShouldNotContain(secret);
            result.Stderr.ShouldNotContain(secret);
        }
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_reported_and_the_exit_code_is_3()
    {
        using var temp = new TempDirectory();
        temp.Write("a/appsettings.json", "{ broken");
        var locked = temp.Write("b/appsettings.json", "{}");

        CliResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await CliHarness.RunInAsync(temp.Root, "config", "check", "**/appsettings.json");
        }

        result.ExitCode.ShouldBe(3);
        result.Stderr.ShouldStartWith("error: b/appsettings.json: ");
        result.Stdout.ShouldBe(
            "a/appsettings.json:1:3: invalid-json: 'b' is an invalid start of a property name. Expected a '\"'.\n"
            + "Checked 1 file: 1 problem in 1 file.\n");
    }
}
