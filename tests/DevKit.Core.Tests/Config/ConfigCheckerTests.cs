using System.Text;
using DevKit.Core.Config;
using DevKit.Core.Json;

namespace DevKit.Core.Tests.Config;

public sealed class ConfigCheckerTests
{
    private const string Base = """
        {
          // what every environment shares
          "Logging": {
            "LogLevel": {
              "Default": "Information",
              "Microsoft.AspNetCore": "Warning",
            },
          },
          "ConnectionStrings": {},
          "AllowedOrigins": [ "https://a.example" ],
          "Serilog": { "WriteTo": [ { "Name": "Console", "Args": { "theme": "Code" } } ] },
          "FeatureFlags": null,
          "ApiKey": "base-secret-value",
        }
        """;

    private static ConfigFileResult Check(string text, string name = "appsettings.json", bool jsonc = false) =>
        ConfigChecker.Check(Encoding.UTF8.GetBytes(text), name, jsonc);

    private static IReadOnlyList<ConfigProblem> Compare(string environment, string baseText = Base) =>
        ConfigChecker.CompareWithBase(Check(environment, "appsettings.Production.json"), Check(baseText));

    [Fact]
    public void A_valid_appsettings_file_has_no_problems_and_keys_to_compare()
    {
        var result = Check(Base);

        result.Problems.ShouldBeEmpty();
        result.HasKeys.ShouldBeTrue();
    }

    [Fact]
    public void Appsettings_files_are_checked_as_dotnet_loads_configuration()
    {
        var result = Check("{\n  \"Logging\": {\"LogLevel\": {\"Default\": \"Warning\"}},\n  \"logging\": {\"loglevel\": {\"default\": \"Error\"}}\n}");

        result.Problems.ShouldBe([
            new ConfigProblem(
                ConfigRules.DuplicateKey,
                "A duplicate key 'logging:loglevel:default' was found; it is already set at line 2 as 'Logging:LogLevel:Default' (keys ignore case).",
                3,
                28,
                "logging:loglevel:default"),
        ]);
        result.HasKeys.ShouldBeTrue(); // a duplicate key does not stop the comparison of keys
    }

    [Theory]
    [InlineData("[1, 2]", ConfigRules.NotAnObject, 1, 1)]
    [InlineData("{\"a\": }", ConfigRules.InvalidJson, 1, 7)]
    [InlineData("", ConfigRules.InvalidJson, 1, 1)]
    [InlineData("{\"a\": \"\\ud800\"}", ConfigRules.InvalidString, 1, 7)]
    public void Each_kind_of_configuration_problem_has_its_rule_and_position(string text, string rule, long line, long column)
    {
        var problem = Check(text).Problems.ShouldHaveSingleItem();

        problem.Rule.ShouldBe(rule);
        (problem.Line, problem.Column).ShouldBe((line, column));
    }

    [Fact]
    public void A_file_that_dotnet_cannot_read_as_an_object_has_no_keys()
    {
        Check("[1]").HasKeys.ShouldBeFalse();
        Check("{").HasKeys.ShouldBeFalse();
    }

    [Fact]
    public void Columns_count_characters_not_bytes()
    {
        // "é" and "☕" are 2 and 3 bytes in UTF-8, one character each.
        var result = Check("{\"é☕\": 1, \"É☕\": 2}");

        var problem = result.Problems.ShouldHaveSingleItem();
        problem.Rule.ShouldBe(ConfigRules.DuplicateKey);
        problem.Column.ShouldBe(11);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 4, 3)] // after "é", two bytes
    [InlineData(2, 2, 2)]
    [InlineData(2, 99, 4)] // past the end of the text
    [InlineData(0, 5, 5)] // no such line: the byte position is kept
    [InlineData(3, 5, 5)]
    [InlineData(1, 0, 0)]
    public void Byte_positions_become_character_columns(long line, long position, long column)
    {
        var json = "\"é\"\n[1]"u8;

        new JsonLineMap(json).Column(json, line, position).ShouldBe(column);
    }

    [Fact]
    public void Bytes_that_are_not_text_are_an_encoding_problem()
    {
        byte[] latin1 = [.. "{\"Name\": \"Jos"u8.ToArray(), 0xE9, .. "\"}"u8.ToArray()];

        var problem = ConfigChecker.Check(latin1, "appsettings.json").Problems.ShouldHaveSingleItem();

        problem.Rule.ShouldBe(ConfigRules.InvalidEncoding);
        problem.Message.ShouldStartWith("The input is not UTF-8 (byte 0xE9)");
        (problem.Line, problem.Column).ShouldBe((1L, 14L));
        ConfigChecker.Check(latin1, "settings.json").Problems.ShouldHaveSingleItem().Rule.ShouldBe(ConfigRules.InvalidEncoding);
    }

    [Fact]
    public void Utf16_appsettings_files_are_read_as_dotnet_reads_them()
    {
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("{\"a\": 1, // one\n\"A\": 2}")).ToArray();

        var problem = ConfigChecker.Check(bytes, "appsettings.json").Problems.ShouldHaveSingleItem();

        problem.Rule.ShouldBe(ConfigRules.DuplicateKey);
        (problem.Line, problem.Column).ShouldBe((2L, 1L));
    }

    [Theory]
    [InlineData("settings.json", false, ConfigRules.InvalidJson)]
    [InlineData("settings.json", true, null)]
    [InlineData("Properties/launchSettings.json", false, null)]
    [InlineData("tsconfig.jsonc", false, null)]
    public void Other_files_are_strict_json_unless_named_or_asked_to_be_jsonc(string name, bool jsonc, string? rule)
    {
        var result = Check("{\"a\": 1, // one\n}", name, jsonc);

        if (rule is null)
        {
            result.Problems.ShouldBeEmpty();
        }
        else
        {
            var problem = result.Problems.ShouldHaveSingleItem();
            problem.Rule.ShouldBe(rule);
            problem.Message.ShouldBe(
                "'/' is an invalid start of a property name. Expected a '\"'. It is valid JSONC, though: --jsonc allows comments and trailing commas.");
            (problem.Line, problem.Column).ShouldBe((1L, 10L));
        }

        result.HasKeys.ShouldBeFalse();
    }

    [Fact]
    public void Other_files_report_a_name_repeated_in_one_object_by_its_path()
    {
        var result = Check("{\n  \"a\": 1,\n  \"items\": [1, {\"id\": 1, \"id\": 2}],\n  \"a\": 3,\n  \"first name\": [], \"first name\": {}\n}", "data.json");

        result.Problems.ShouldBe([
            new ConfigProblem(
                ConfigRules.DuplicateKey,
                "The property $.items[1].id is set more than once in its object; it is first set at line 3. Most JSON readers keep only the last value.",
                3,
                26,
                "$.items[1].id"),
            new ConfigProblem(
                ConfigRules.DuplicateKey,
                "The property $.a is set more than once in its object; it is first set at line 2. Most JSON readers keep only the last value.",
                4,
                3,
                "$.a"),
            new ConfigProblem(
                ConfigRules.DuplicateKey,
                "The property $['first name'] is set more than once in its object; it is first set at line 5. Most JSON readers keep only the last value.",
                5,
                21,
                "$['first name']"),
        ]);
    }

    [Theory]
    [InlineData("""{"paths": {"@App/*": ["a"], "@app/*": ["b"]}}""")] // names differ in case only
    [InlineData("""{"a": {"id": 1}, "b": {"id": 1}}""")] // the same name in different objects
    [InlineData("""[{"id": 1}, {"id": 2}]""")]
    [InlineData("""{"\ud800": 1, "\udc00": 2}""")] // unpaired surrogates, compared as written
    public void Other_files_may_repeat_a_name_in_another_object_or_spelling(string text)
    {
        Check(text, "tsconfig.jsonc").Problems.ShouldBeEmpty();
    }

    [Fact]
    public void An_unpaired_surrogate_name_repeated_as_written_is_reported()
    {
        Check("""{"\ud800": 1, "\ud800": 2}""", "data.json").Problems.ShouldHaveSingleItem().Rule.ShouldBe(ConfigRules.DuplicateKey);
    }

    [Theory]
    [InlineData("appsettings.Development.json", true)]
    [InlineData("src/Api/APPSETTINGS.PRODUCTION.JSON", true)]
    [InlineData("appsettings.Production.EU.json", true)]
    [InlineData("appsettings.json", false)]
    [InlineData("appsettings..json", false)]
    [InlineData("appsettings-local.json", false)]
    [InlineData("appsettings.Development.json.bak", false)]
    [InlineData("myappsettings.Development.json", false)]
    public void Environment_files_are_named_appsettings_dot_environment_dot_json(string path, bool expected)
    {
        ConfigChecker.IsEnvironmentFileName(path).ShouldBe(expected);
    }

    [Fact]
    public void An_environment_key_missing_from_the_base_file_is_reported_with_its_full_path_and_position()
    {
        var problems = Compare("""
            {
              "Loging": { "LogLevel": { "Default": "Debug" } },
              "Logging": { "LogLevel": { "Microsoft.EntityFrameworkCore": "Information" } },
              "ApiKey": "env-secret-value"
            }
            """);

        problems.ShouldBe([
            new ConfigProblem(
                ConfigRules.EnvKeyNotInBase,
                "The key 'Loging:LogLevel:Default' is not in appsettings.json: if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.",
                2,
                29,
                "Loging:LogLevel:Default"),
            new ConfigProblem(
                ConfigRules.EnvKeyNotInBase,
                "The key 'Logging:LogLevel:Microsoft.EntityFrameworkCore' is not in appsettings.json: if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.",
                3,
                30,
                "Logging:LogLevel:Microsoft.EntityFrameworkCore"),
        ]);
    }

    [Theory]
    [InlineData("""{"logging": {"loglevel": {"DEFAULT": "Debug"}}}""")] // keys ignore case, as in .NET
    [InlineData("""{"Logging": {"LogLevel": {}}}""")] // a section the base file has
    [InlineData("""{"Logging": "off"}""")]
    [InlineData("""{"ConnectionStrings": {"Default": "Server=x"}}""")] // below an empty object
    [InlineData("""{"FeatureFlags": {"Beta": true}}""")] // below null
    [InlineData("""{"AllowedOrigins": ["https://a.example", "https://b.example"]}""")] // an array with more items
    [InlineData("""{"Serilog": {"WriteTo": [{"Name": "Console"}, {"Name": "File", "Args": {"path": "log.txt"}}]}}""")]
    [InlineData("""{"Serilog": {"WriteTo": {"0": {"Args": {"theme": "Literate"}}}}}""")]
    [InlineData("{}")]
    public void Overrides_of_keys_and_sections_the_base_file_has_are_not_reported(string environment)
    {
        Compare(environment).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"Serilog": {"WriteTo": [{"Name": "Console", "Args": {"formatter": "json"}}]}}""", "Serilog:WriteTo:0:Args:formatter")]
    [InlineData("""{"ApiKey": {"Primary": "x"}}""", "ApiKey:Primary")] // the base file sets a value, not a section
    [InlineData("""{"Logging": {"LogLevel": {"Default": {"0": "x"}}}}""", "Logging:LogLevel:Default:0")]
    [InlineData("""{"AllowedOrigins": {"Extra": "x"}}""", "AllowedOrigins:Extra")] // not an index
    public void New_keys_inside_existing_items_and_values_are_reported(string environment, string key)
    {
        Compare(environment).ShouldHaveSingleItem().Key.ShouldBe(key);
    }

    [Fact]
    public void An_empty_array_in_the_base_file_takes_any_items()
    {
        Compare("""{"Hosts": ["a", "b"]}""", """{"Hosts": []}""").ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_is_compared_when_either_file_cannot_be_read_as_configuration()
    {
        var environment = Check("""{"Unknown": 1}""", "appsettings.Production.json");

        ConfigChecker.CompareWithBase(environment, Check("[1]")).ShouldBeEmpty();
        ConfigChecker.CompareWithBase(Check("{", "appsettings.Production.json"), Check(Base)).ShouldBeEmpty();
        ConfigChecker.CompareWithBase(environment, Check("{}", "settings.json")).ShouldBeEmpty();
    }

    [Fact]
    public void The_base_file_name_in_the_message_can_be_given()
    {
        var problem = ConfigChecker.CompareWithBase(Check("""{"X": 1}""", "appsettings.Production.json"), Check("{}"), "AppSettings.json")
            .ShouldHaveSingleItem();

        problem.Message.ShouldStartWith("The key 'X' is not in AppSettings.json: ");
    }

    [Fact]
    public void No_problem_ever_holds_a_value_from_the_files()
    {
        string[] secrets = ["base-secret-value", "env-secret-value", "Server=secret", "hunter2"];
        const string Environment = """{"ApiKey": "env-secret-value", "apikey": "hunter2", "Db": "Server=secret"}""";

        List<ConfigProblem> problems =
        [
            .. Check(Environment, "appsettings.Production.json").Problems, // a duplicate key
            .. Compare(Environment), // a key the base file does not have
            .. Check("""{"Password": "hunter2", "Token": tru}""").Problems, // invalid JSON
            .. Check("""{"Token": tru, "Password": "hunter2"}""").Problems, // .NET's message quotes the rest of the input
            .. Check("""{"Token": nul, "Password": "hunter2"}""", "data.json").Problems,
            .. Check("""{"Token": "hunter2", "Token": "env-secret-value"}""", "data.json").Problems, // a repeated name
        ];

        problems.Select(problem => problem.Rule).ShouldBe(
            [ConfigRules.DuplicateKey, ConfigRules.EnvKeyNotInBase, ConfigRules.InvalidJson, ConfigRules.InvalidJson, ConfigRules.InvalidJson, ConfigRules.DuplicateKey]);
        foreach (var problem in problems)
        {
            foreach (var secret in secrets)
            {
                problem.Message.ShouldNotContain(secret);
                (problem.Key ?? string.Empty).ShouldNotContain(secret);
            }
        }
    }
}
