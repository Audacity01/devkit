using System.Runtime.Versioning;
using System.Text;

namespace DevKit.Cli.Tests;

public sealed class ConfigSubstituteCommandTests
{
    // Distinctive enough that finding any part of it in the output would be a leak.
    private const string Secret = "Zq9-s3cr3t-pa55w0rd-do-not-print";

    private const string AppSettings = """
        {
          // The connection string is set at deploy time.
          "ConnectionStrings": {
            "Default": "Server=localhost;Database=dev", /* placeholder */
          },
          "Logging": { "LogLevel": { "Default": "Information" } },
          "Port": 8080,
          "Features": [ { "Name": "search", "Enabled": false } ],
        }

        """;

    private const string NoMatchError =
        "error: no key in these files matches an environment variable, so nothing was substituted. Variable names match keys "
        + "case-sensitively, with '.', '__' or ':' between levels, such as ConnectionStrings__Default.\n";

    private static Task<CliResult> RunAsync(TempDirectory temp, IReadOnlyDictionary<string, string> environment, params string[] args) =>
        CliHarness.RunAsync(["config", "substitute", .. args], stdin: null, environment: environment, workingDirectory: temp.Root);

    private static Dictionary<string, string> Variables(params (string Name, string Value)[] variables) =>
        variables.ToDictionary(v => v.Name, v => v.Value);

    [Fact]
    public async Task Substitutes_existing_keys_and_lists_them_without_their_values()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", AppSettings);
        var environment = Variables(
            ("ConnectionStrings__Default", Secret),
            ("Logging.LogLevel.Default", "Warning"),
            ("Port", "9090"),
            ("Features:0:Enabled", "true"),
            ("Unrelated", "x"));

        var result = await RunAsync(temp, environment, "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe(
            "appsettings.json\n" +
            "  ConnectionStrings.Default (from ConnectionStrings__Default)\n" +
            "  Logging.LogLevel.Default\n" +
            "  Port\n" +
            "  Features.0.Enabled (from Features:0:Enabled)\n" +
            "Substituted 4 keys in 1 file.\n");
        temp.Read("appsettings.json").ShouldBe($$"""
            {
              // The connection string is set at deploy time.
              "ConnectionStrings": {
                "Default": "{{Secret}}", /* placeholder */
              },
              "Logging": { "LogLevel": { "Default": "Warning" } },
              "Port": 9090,
              "Features": [ { "Name": "search", "Enabled": true } ],
            }

            """);
    }

    [Fact]
    public async Task Dry_run_lists_the_keys_and_changes_no_file()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", AppSettings);
        temp.Write("appsettings.Staging.json", """{"Other": 1}""");

        var result = await RunAsync(
            temp, Variables(("Port", "1")), "--files", "appsettings.json,appsettings.Staging.json", "--dry-run");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "appsettings.json\n" +
            "  Port\n" +
            "appsettings.Staging.json\n" +
            "  no key matches a variable\n" +
            "Dry run: 1 key in 1 of 2 files would be substituted; no file was changed.\n");
        temp.Read("appsettings.json").ShouldBe(AppSettings);
    }

    [Fact]
    public async Task Nothing_to_substitute_fails_like_the_action_and_changes_no_file()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", AppSettings);

        var result = await RunAsync(temp, Variables(("connectionstrings__default", Secret)), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBe("appsettings.json\n  no key matches a variable\n");
        result.Stderr.ShouldBe(NoMatchError);
        temp.Read("appsettings.json").ShouldBe(AppSettings);
    }

    [Fact]
    public async Task A_dry_run_with_nothing_to_substitute_fails_too()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", "{}");

        var result = await RunAsync(temp, Variables(), "--files", "appsettings.json", "--dry-run");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(NoMatchError);
    }

    [Fact]
    public async Task Takes_comma_separated_and_repeated_patterns_and_lists_each_file_once()
    {
        using var temp = new TempDirectory();
        temp.Write("a.json", """{"Port": 1}""");
        temp.Write("b.json", """{"Port": 2}""");
        temp.Write("c.json", """{"Port": 3}""");

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", " b.json , a.json,", "--files", "*.json\r\nc.json\n");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("b.json\n  Port\na.json\n  Port\nc.json\n  Port\nSubstituted 3 keys in 3 files.\n");
        temp.Read("c.json").ShouldBe("""{"Port": 9}""");
    }

    [Fact]
    public async Task Globs_search_below_their_directory_including_hidden_files_but_not_git()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"Port": 1}""");
        temp.Write("src/Web/appsettings.Production.json", """{"Port": 2}""");
        temp.Write("src/Web/bin/Release/publish/appsettings.json", """{"Port": 3}""");
        temp.Write(".config/appsettings.json", """{"Port": 4}""");
        temp.Write(".git/appsettings.json", """{"Port": 5}""");
        temp.Write("src/Web/settings.json", """{"Port": 6}""");

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "**/appsettings*.json", "--dry-run");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "appsettings.json\n  Port\n" +
            ".config/appsettings.json\n  Port\n" +
            "src/Web/appsettings.Production.json\n  Port\n" +
            "src/Web/bin/Release/publish/appsettings.json\n  Port\n" +
            "Dry run: 4 keys in 4 files would be substituted; no file was changed.\n");
    }

    [Fact]
    public async Task A_star_stays_within_one_directory()
    {
        using var temp = new TempDirectory();
        temp.Write("config/app.json", """{"Port": 1}""");
        temp.Write("config/prod/app.json", """{"Port": 2}""");
        temp.Write("config/prod/eu/app.json", """{"Port": 3}""");

        var top = await RunAsync(temp, Variables(("Port", "9")), "--files", "config/*.json", "--dry-run");
        var second = await RunAsync(temp, Variables(("Port", "9")), "--files", "config/*/app.json", "--dry-run");
        var question = await RunAsync(temp, Variables(("Port", "9")), "--files", "config/ap?.json", "--dry-run");

        top.Stdout.ShouldStartWith("config/app.json\n  Port\nDry run:");
        second.Stdout.ShouldStartWith("config/prod/app.json\n  Port\nDry run:");
        question.Stdout.ShouldStartWith("config/app.json\n  Port\nDry run:");
    }

    [Theory]
    [InlineData("config\\app.json")]
    [InlineData("config\\*.json")]
    [InlineData("./config/app.json")]
    public async Task Backslashes_separate_directories_on_every_os(string pattern)
    {
        using var temp = new TempDirectory();
        temp.Write("config/app.json", """{"Port": 1}""");

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", pattern, "--dry-run");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldStartWith("config/app.json\n  Port\n");
    }

    [Fact]
    public async Task An_absolute_pattern_outside_the_working_directory_is_shown_with_its_full_path()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var file = elsewhere.Write("app.json", """{"Port": 1}""");
        var glob = Path.Combine(elsewhere.Root, "*.json");

        var byPath = await RunAsync(temp, Variables(("Port", "9")), "--files", file, "--dry-run");
        var byGlob = await RunAsync(temp, Variables(("Port", "9")), "--files", glob, "--dry-run");

        byPath.Stdout.ShouldStartWith($"{file.Replace('\\', '/')}\n  Port\n");
        byGlob.Stdout.ShouldStartWith($"{file.Replace('\\', '/')}\n  Port\n");
    }

    [Theory]
    [InlineData("missing.json", "error: No such file: 'missing.json'.\n")]
    [InlineData("nothing/*.json", "error: No file matches 'nothing/*.json'.\n")]
    [InlineData("*.yaml", "error: No file matches '*.yaml'.\n")]
    public async Task A_pattern_that_selects_no_file_fails_with_the_io_exit_code(string pattern, string error)
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"Port": 1}""");

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", $"appsettings.json,{pattern}");

        result.ExitCode.ShouldBe(3);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(error);
        temp.Read("appsettings.json").ShouldBe("""{"Port": 1}""");
    }

    [Theory]
    [InlineData(new[] { "--files", "config" }, "error: 'config' is a directory: name the files, or use a glob such as 'config/*.json'.\n")]
    [InlineData(new[] { "--files", "config/" }, "error: 'config/' is a directory: name the files, or use a glob such as 'config/*.json'.\n")]
    [InlineData(new[] { "--files", " , " }, "error: --files names no file: give paths or globs separated by commas, such as --files appsettings.json.\n")]
    public async Task Usage_errors_exit_with_2(string[] args, string error)
    {
        using var temp = new TempDirectory();
        temp.Write("config/app.json", "{}");

        var result = await RunAsync(temp, Variables(), args);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe(error);
    }

    [Fact]
    public async Task Files_is_required()
    {
        var result = await CliHarness.RunAsync("config", "substitute");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: Option '--files' is required.\n");
    }

    // The next five ports the main tests of microsoft/variable-substitution (src/Tests/variableSubstitution.test.ts):
    // a valid JSON file is processed, invalid JSON is not, and XML and YAML files, which devkit does not support yet,
    // are refused with a link to the issue that tracks them.
    [Fact]
    public async Task Valid_json_is_substituted()
    {
        using var temp = new TempDirectory();
        temp.Write("test.json", """
            {
                "glossary": {
                    "title": "example glossary",
                    "GlossDiv": {
                        "title": "S",
                        "GlossList": {
                            "GlossEntry": {
                                "ID": "SGML",
                                "GlossDef": {
                                    "para": "A meta-markup language, used to create markup languages such as DocBook.",
                                    "GlossSeeAlso": ["GML", "XML"]
                                },
                                "GlossSee": "markup"
                            }
                        }
                    }
                }
            }
            """);

        var result = await RunAsync(
            temp,
            Variables(("glossary.GlossDiv.GlossList.GlossEntry.GlossDef.GlossSeeAlso.1", "JSON"), ("glossary.title", "new")),
            "--files",
            "test.json");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "test.json\n  glossary.title\n  glossary.GlossDiv.GlossList.GlossEntry.GlossDef.GlossSeeAlso.1\nSubstituted 2 keys in 1 file.\n");
        temp.Read("test.json").ShouldContain("""["GML", "JSON"]""");
    }

    [Fact]
    public async Task Invalid_json_is_an_error_and_no_file_is_changed()
    {
        using var temp = new TempDirectory();
        temp.Write("a.json", """{"glossary": {"title": "a"}}""");
        temp.Write("Wrong_test.json", "{\n    \"glossary\": {\n        \"title\": \"example glossary\"\n\t\t\"GlossDiv\": {}\n    }\n}\n");

        var result = await RunAsync(temp, Variables(("glossary.title", "new")), "--files", "a.json,Wrong_test.json");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith("error: Wrong_test.json: invalid JSONC at line 4, position 3: '\"' is invalid after a value.");
        result.Stderr.ShouldEndWith(" No file was changed.\n");
        temp.Read("a.json").ShouldBe("""{"glossary": {"title": "a"}}""");
    }

    [Theory]
    [InlineData("Web.config", "<configuration>\n  <appSettings>\n    <add key=\"Port\" value=\"1\" />\n  </appSettings>\n</configuration>\n", "XML", ConfigIssue.Xml)]
    [InlineData("settings.xml", "<settings/>", "XML", ConfigIssue.Xml)]
    [InlineData("app.settings", "  <?xml version=\"1.0\"?><a/>", "XML", ConfigIssue.Xml)]
    [InlineData("test.yaml", "name: Martin D'vloper\njob: Developer\nfoods:\n    - Apple\n", "YAML", ConfigIssue.Yaml)]
    [InlineData("Wrong_test.yml", "name: [unclosed\n  - x: : y\n", "YAML", ConfigIssue.Yaml)]
    public async Task Xml_and_yaml_files_are_refused_with_a_link_and_no_file_is_changed(
        string fileName, string content, string format, ConfigIssue issue)
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"Port": 1}""");
        temp.Write(fileName, content);

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", $"appsettings.json,{fileName}");

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        var url = issue == ConfigIssue.Xml ? "https://github.com/Audacity01/devkit/issues/16" : "https://github.com/Audacity01/devkit/issues/17";
        result.Stderr.ShouldBe(
            $"error: {fileName}: {format} files are not supported yet, only JSON and JSONC, so no file was changed. "
            + $"Support for {format} is tracked in {url}; add a +1 there if you need it.\n");
        temp.Read("appsettings.json").ShouldBe("""{"Port": 1}""");
        temp.Read(fileName).ShouldBe(content);
    }

    [Fact]
    public async Task A_yaml_file_that_holds_json_is_substituted_as_json()
    {
        using var temp = new TempDirectory();
        temp.Write("values.yml", """{"Port": 1}""");

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "values.yml");

        result.ExitCode.ShouldBe(0);
        temp.Read("values.yml").ShouldBe("""{"Port": 9}""");
    }

    [Fact]
    public async Task Keeps_the_byte_order_mark_and_crlf_line_endings()
    {
        using var temp = new TempDirectory();
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\r\n  \"Name\": \"old\", // é\r\n  \"Port\": 1\r\n}\r\n")];
        var file = temp.WriteBytes("appsettings.json", original);

        var result = await RunAsync(temp, Variables(("Name", "Zoë")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        File.ReadAllBytes(file).ShouldBe(
            [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\r\n  \"Name\": \"Zoë\", // é\r\n  \"Port\": 1\r\n}\r\n")]);
    }

    [Fact]
    public async Task Keeps_utf16_files_in_utf16()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteBytes(
            "appsettings.json", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("""{"Port": 1}""")]);

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        File.ReadAllBytes(file).ShouldBe([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("""{"Port": 9}""")]);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task A_file_only_its_owner_may_read_keeps_that_mode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        using var temp = new TempDirectory();
        var file = temp.Write("appsettings.json", """{"Db": {"Password": "x"}}""");
        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(file, OwnerOnly);

        var result = await RunAsync(temp, Variables(("Db__Password", Secret)), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        temp.Read("appsettings.json").ShouldBe($$$"""{"Db": {"Password": "{{{Secret}}}"}}""");
        File.GetUnixFileMode(file).ShouldBe(OwnerOnly);
    }

    [Fact]
    public async Task A_file_whose_values_are_already_right_is_not_rewritten()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("appsettings.json", """{"Port": 9}""");
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, written);

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldEndWith("Substituted 1 key in 1 file.\n");
        File.GetLastWriteTimeUtc(file).ShouldBe(written);
    }

    [Fact]
    public async Task A_file_that_is_not_text_is_an_error()
    {
        using var temp = new TempDirectory();
        temp.WriteBytes("latin1.json", [(byte)'{', (byte)'"', 0xE9, (byte)'"', (byte)':', (byte)'1', (byte)'}']);

        var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "latin1.json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe("error: latin1.json: cannot read it as text (not UTF-8, UTF-16 or UTF-32 text). No file was changed.\n");
    }

    [Fact]
    public async Task Conflicting_variables_are_an_error_that_names_them()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"ConnectionStrings": {"Default": "dev"}}""");

        var result = await RunAsync(
            temp,
            Variables(("ConnectionStrings__Default", Secret), ("ConnectionStrings.Default", "other")),
            "--files",
            "appsettings.json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: appsettings.json: The variables 'ConnectionStrings.Default' and 'ConnectionStrings__Default' name the same key, "
            + "'ConnectionStrings.Default', with different values; set only one of them. No file was changed.\n");
    }

    [Fact]
    public async Task A_read_only_file_stops_the_run_before_any_file_is_written()
    {
        Assert.SkipWhen(
            Environment.IsPrivilegedProcess && !OperatingSystem.IsWindows(), "root may write to read-only files.");
        using var temp = new TempDirectory();
        temp.Write("a.json", """{"Port": 1}""");
        var locked = temp.Write("b.json", """{"Port": 2}""");
        File.SetAttributes(locked, File.GetAttributes(locked) | FileAttributes.ReadOnly);
        try
        {
            var result = await RunAsync(temp, Variables(("Port", "9")), "--files", "a.json,b.json");

            result.ExitCode.ShouldBe(3);
            result.Stderr.ShouldStartWith("error: ");
            temp.Read("a.json").ShouldBe("""{"Port": 1}""");
            temp.Read("b.json").ShouldBe("""{"Port": 2}""");
        }
        finally
        {
            File.SetAttributes(locked, File.GetAttributes(locked) & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public async Task Ignores_the_variables_ci_systems_set_for_themselves()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"system": {"debug": "no"}, "Port": 1}""");

        var result = await RunAsync(temp, Variables(("system.debug", "true"), ("Port", "2")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(0);
        temp.Read("appsettings.json").ShouldBe("""{"system": {"debug": "no"}, "Port": 2}""");
    }

    public static TheoryData<string, string[], string> LeakScenarios() => new()
    {
        { "substitutes", ["--files", "appsettings.json"], """{"Secret": "x", "Number": 1, "Flag": true, "Section": {"a": 1}, "Null": null}""" },
        { "dry run", ["--files", "appsettings.json", "--dry-run"], """{"Secret": "x", "Number": 1, "Flag": true}""" },
        { "nothing matches", ["--files", "appsettings.json"], """{"Other": "x"}""" },
        { "invalid file", ["--files", "appsettings.json"], """{"Secret": "x" "Number": 1}""" },
        { "unsupported file", ["--files", "Web.config"], """<appSettings><add key="Secret" value="x"/></appSettings>""" },
        { "missing file", ["--files", "missing.json"], "{}" },
        { "usage error", ["--files", "appsettings.json", "--no-such-option"], """{"Secret": "x"}""" },
    };

    [Theory]
    [MemberData(nameof(LeakScenarios))]
    public async Task No_value_ever_appears_in_the_output(string scenario, string[] args, string content)
    {
        using var temp = new TempDirectory();
        temp.Write(args[1] == "Web.config" ? "Web.config" : "appsettings.json", content);
        var environment = Variables(
            ("Secret", Secret),
            ("Number", Secret),
            ("Flag", Secret),
            ("Section", Secret),
            ("Null", Secret),
            ("Section.a", Secret + "-nested"));

        var result = await RunAsync(temp, environment, args);

        result.ExitCode.ShouldNotBe(130, scenario);
        foreach (var fragment in new[] { Secret, "s3cr3t", "pa55w0rd" })
        {
            result.Stdout.ShouldNotContain(fragment, Case.Insensitive, scenario);
            result.Stderr.ShouldNotContain(fragment, Case.Insensitive, scenario);
        }
    }

    [Fact]
    public async Task No_value_appears_in_the_output_when_two_secrets_conflict()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"Db": {"Password": "x"}}""");

        var result = await RunAsync(
            temp, Variables(("Db__Password", Secret), ("Db.Password", Secret + "-2")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(1);
        (result.Stdout + result.Stderr).ShouldNotContain("s3cr3t");
    }

    [Fact]
    public async Task No_value_appears_in_the_output_when_a_value_is_not_valid_unicode()
    {
        using var temp = new TempDirectory();
        temp.Write("appsettings.json", """{"Db": {"Password": "x"}}""");

        var result = await RunAsync(temp, Variables(("Db__Password", Secret + "\uD800")), "--files", "appsettings.json");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(
            "error: appsettings.json: The value of 'Db__Password' is not valid Unicode text: it has an unpaired surrogate. "
            + "No file was changed.\n");
    }

    [Fact]
    public void By_default_the_console_sees_the_process_environment_and_current_directory()
    {
        var name = $"DEVKIT_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(name, "value");
        try
        {
            var console = new CliConsole
            {
                OpenStandardInput = () => Stream.Null,
                StandardOutput = Stream.Null,
                Out = TextWriter.Null,
                Error = TextWriter.Null,
                IsInputRedirected = false,
            };

            console.GetEnvironmentVariables()[name].ShouldBe("value");
            console.WorkingDirectory.ShouldBe(Environment.CurrentDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    public enum ConfigIssue
    {
        Xml,
        Yaml,
    }
}
