using System.Text;
using System.Text.Json;
using DevKit.Core.Config;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Config;

public sealed class ConfigReportTests
{
    private static readonly ConfigProblem s_duplicate = new(
        ConfigRules.DuplicateKey, "A duplicate key 'AllowedHosts' was found; it is already set at line 4.", 5, 3, "AllowedHosts");

    private static readonly ConfigProblem s_noPosition = new(ConfigRules.InvalidJson, "The input is broken.", null, null);

    private static readonly ConfigFileReport[] s_files =
    [
        new("src/Api/appsettings.json", []),
        new("src/Api/appsettings.Production.json", [s_duplicate, s_noPosition]),
    ];

    private static async Task<string> WriteAsync(ConfigReportFormat format, IReadOnlyList<ConfigFileReport> files)
    {
        var output = new MemoryStream();
        await ConfigReport.WriteAsync(output, format, files, Ct);
        return ToText(output);
    }

    [Fact]
    public async Task Text_has_a_line_per_problem_and_a_summary()
    {
        var text = await WriteAsync(ConfigReportFormat.Text, s_files);

        text.ShouldBe(
            "src/Api/appsettings.Production.json:5:3: duplicate-key: A duplicate key 'AllowedHosts' was found; it is already set at line 4.\n"
            + "src/Api/appsettings.Production.json: invalid-json: The input is broken.\n"
            + "Checked 2 files: 2 problems in 1 file.\n");
    }

    [Theory]
    [InlineData(0, "Checked 0 files: no problems found.")]
    [InlineData(1, "Checked 1 file: no problems found.")]
    [InlineData(3, "Checked 3 files: no problems found.")]
    public void The_summary_counts_files(int count, string expected)
    {
        ConfigReport.Summary([.. Enumerable.Range(0, count).Select(i => new ConfigFileReport($"{i}.json", []))]).ShouldBe(expected);
    }

    [Fact]
    public void The_summary_counts_problems_and_the_files_that_have_them()
    {
        ConfigReport.Summary([new("a.json", [s_duplicate]), new("b.json", [])]).ShouldBe("Checked 2 files: 1 problem in 1 file.");
        ConfigReport.Summary([new("a.json", [s_duplicate]), new("b.json", [s_duplicate])]).ShouldBe("Checked 2 files: 2 problems in 2 files.");
    }

    [Fact]
    public async Task Json_is_one_object_with_every_problem()
    {
        var text = await WriteAsync(ConfigReportFormat.Json, s_files);

        text.ShouldBe("""
            {
              "filesChecked": 2,
              "problems": [
                {
                  "path": "src/Api/appsettings.Production.json",
                  "line": 5,
                  "column": 3,
                  "rule": "duplicate-key",
                  "key": "AllowedHosts",
                  "message": "A duplicate key 'AllowedHosts' was found; it is already set at line 4."
                },
                {
                  "path": "src/Api/appsettings.Production.json",
                  "rule": "invalid-json",
                  "message": "The input is broken."
                }
              ]
            }

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Json_without_problems_has_an_empty_list()
    {
        using var document = JsonDocument.Parse(await WriteAsync(ConfigReportFormat.Json, [new("a.json", [])]));

        document.RootElement.GetProperty("filesChecked").GetInt32().ShouldBe(1);
        document.RootElement.GetProperty("problems").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GitHub_gets_error_workflow_commands_then_the_summary()
    {
        var text = await WriteAsync(ConfigReportFormat.GitHub, s_files);

        text.ShouldBe(
            "::error file=src/Api/appsettings.Production.json,line=5,col=3,title=devkit config check%3A duplicate-key::A duplicate key 'AllowedHosts' was found; it is already set at line 4.\n"
            + "::error file=src/Api/appsettings.Production.json,title=devkit config check%3A invalid-json::The input is broken.\n"
            + "Checked 2 files: 2 problems in 1 file.\n");
    }

    [Fact]
    public void GitHub_properties_and_data_are_escaped_as_the_actions_toolkit_escapes_them()
    {
        var problem = new ConfigProblem(ConfigRules.DuplicateKey, "100% sure: a\r\nb, c", 1, 2);

        ConfigReport.GitHubAnnotation("dir,1/a:b%.json", problem).ShouldBe(
            "::error file=dir%2C1/a%3Ab%25.json,line=1,col=2,title=devkit config check%3A duplicate-key::100%25 sure: a\\r\\nb, c");
    }

    [Fact]
    public async Task Azure_pipelines_gets_logissue_commands_then_the_summary()
    {
        var text = await WriteAsync(ConfigReportFormat.AzurePipelines, s_files);

        text.ShouldBe(
            "##vso[task.logissue type=error;sourcepath=src/Api/appsettings.Production.json;linenumber=5;columnnumber=3;code=duplicate-key]A duplicate key 'AllowedHosts' was found; it is already set at line 4.\n"
            + "##vso[task.logissue type=error;sourcepath=src/Api/appsettings.Production.json;code=invalid-json]The input is broken.\n"
            + "Checked 2 files: 2 problems in 1 file.\n");
    }

    [Fact]
    public void Azure_pipelines_properties_and_data_are_escaped_as_the_task_library_escapes_them()
    {
        var problem = new ConfigProblem(ConfigRules.DuplicateKey, "100% [sure]; yes", 1, 2);

        ConfigReport.AzurePipelinesIssue("a;b]c%.json", problem).ShouldBe(
            "##vso[task.logissue type=error;sourcepath=a%3Bb%5Dc%AZP25.json;linenumber=1;columnnumber=2;code=duplicate-key]100%AZP25 [sure]; yes");
    }

    [Fact]
    public void A_line_without_a_column_is_written_without_one()
    {
        var problem = new ConfigProblem(ConfigRules.InvalidJson, "Broken.", 7, null);

        ConfigReport.TextLine("a.json", problem).ShouldBe("a.json:7:1: invalid-json: Broken.");
        ConfigReport.GitHubAnnotation("a.json", problem).ShouldBe("::error file=a.json,line=7,title=devkit config check%3A invalid-json::Broken.");
        ConfigReport.AzurePipelinesIssue("a.json", problem).ShouldBe("##vso[task.logissue type=error;sourcepath=a.json;linenumber=7;code=invalid-json]Broken.");
    }

    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("key 'a\nb'", "key 'a\\nb'")]
    [InlineData("a\r\n\tb\u001b[31m\u007f", "a\\r\\n\\tb\\u001b[31m\\u007f")]
    [InlineData("key '##vso[task.setvariable variable=x]y'", "key '##vso\\[task.setvariable variable=x]y'")]
    [InlineData("##VSO[task.complete]", "##VSO\\[task.complete]")]
    [InlineData("#vso[ and [##vso", "#vso[ and [##vso")]
    public void Text_from_the_files_stays_on_one_line_and_cannot_start_a_logging_command(string text, string expected)
    {
        ConfigReport.Printable(text).ShouldBe(expected);
    }

    [Theory]
    [InlineData(ConfigReportFormat.Text)]
    [InlineData(ConfigReportFormat.GitHub)]
    [InlineData(ConfigReportFormat.AzurePipelines)]
    public async Task A_key_with_a_line_break_cannot_inject_a_workflow_command(ConfigReportFormat format)
    {
        var problem = new ConfigProblem(ConfigRules.DuplicateKey, "A duplicate key 'x\n::error::injected\n##vso[task.setvariable variable=a]b' was found.", 1, 1);

        var text = await WriteAsync(format, [new("a\n::warning::b.json", [problem])]);

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Length.ShouldBe(2); // the problem and the summary
        lines.Count(line => line.StartsWith("::", StringComparison.Ordinal) || line.StartsWith("##vso[", StringComparison.Ordinal))
            .ShouldBe(format == ConfigReportFormat.Text ? 0 : 1);
        lines[0].IndexOf("##vso[", 1, StringComparison.Ordinal).ShouldBe(-1);
    }

    [Fact]
    public async Task Output_is_utf8_with_readable_text()
    {
        var output = new MemoryStream();

        await ConfigReport.WriteAsync(output, ConfigReportFormat.Text, [new("café/appsettings.json", [])], Ct);

        output.ToArray().ShouldBe(Encoding.UTF8.GetBytes("Checked 1 file: no problems found.\n"));
    }
}
