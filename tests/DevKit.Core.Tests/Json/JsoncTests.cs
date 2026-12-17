using System.Text.Json;
using DevKit.Core.Json;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Json;

public sealed class JsoncTests
{
    [Theory]
    [InlineData("appsettings.json", true)]
    [InlineData("appsettings.Development.json", true)]
    [InlineData("appsettings.local.json", true)]
    [InlineData("APPSETTINGS.JSON", true)]
    [InlineData("src/Api/appsettings.Production.json", true)]
    [InlineData("C:\\repo\\Properties\\launchSettings.json", true)]
    [InlineData("Properties/LaunchSettings.json", true)]
    [InlineData("tsconfig.jsonc", true)]
    [InlineData("settings.JSONC", true)]
    [InlineData("settings.json", false)]
    [InlineData("my-appsettings.json", false)]
    [InlineData("appsettings.json.bak", false)]
    [InlineData("appsettings.yaml", false)]
    [InlineData("launchSettings.json5", false)]
    [InlineData("appsettings/config.json", false)]
    [InlineData("", false)]
    public void Jsonc_file_names_are_the_ones_dotnet_reads_as_jsonc(string path, bool expected)
    {
        if (!OperatingSystem.IsWindows() && path.Contains('\\', StringComparison.Ordinal))
        {
            path = path.Replace('\\', '/'); // a backslash is not a separator elsewhere
        }

        Jsonc.IsJsoncFileName(path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("appsettings.json", true)]
    [InlineData("config/AppSettings.Staging.JSON", true)]
    [InlineData("appsettings-local.json", true)]
    [InlineData("launchSettings.json", false)]
    [InlineData("appsettings.jsonc", false)]
    [InlineData("tsconfig.jsonc", false)]
    public void Appsettings_file_names_are_the_ones_dotnet_loads_as_configuration(string path, bool expected)
    {
        Jsonc.IsAppSettingsFileName(path).ShouldBe(expected);
    }

    [Fact]
    public void Null_file_name_is_rejected()
    {
        Should.Throw<ArgumentNullException>(() => Jsonc.IsJsoncFileName(null!));
        Should.Throw<ArgumentNullException>(() => Jsonc.IsAppSettingsFileName(null!));
    }

    [Theory]
    [InlineData("// a list\n[1, 2,]", "valid JSONC (array)")]
    [InlineData("{\"a\": 1, \"A\": 2} /* keys may differ in case only */", "valid JSONC (object)")]
    [InlineData("{\"a\": 1,,}", "invalid JSONC at line 1, position 9: ',' is an invalid start of a property name. Expected a '\"'.")]
    public async Task Validating_jsonc_checks_the_syntax_only(string json, string description)
    {
        var result = await JsonTools.ValidateAsync(FromText(json), JsonSyntax.Jsonc, Ct);

        result.Syntax.ShouldBe(JsonSyntax.Jsonc);
        result.IsValidJsonc.ShouldBeFalse();
        result.Describe().ShouldBe(description);
    }

    [Fact]
    public void The_document_options_are_the_ones_dotnet_configuration_uses()
    {
        var options = Jsonc.DocumentOptions;

        options.CommentHandling.ShouldBe(JsonCommentHandling.Skip);
        options.AllowTrailingCommas.ShouldBeTrue();
        options.MaxDepth.ShouldBe(0); // the parser's default, 64
    }

    [Fact]
    public async Task Strict_validation_says_when_the_input_is_valid_jsonc()
    {
        var trailingComma = await JsonTools.ValidateAsync(FromText("[1, 2,]"), Ct);
        var comment = await JsonTools.ValidateAsync(FromText("{\"a\": 1 // c\n}"), Ct);
        var broken = await JsonTools.ValidateAsync(FromText("{\"a\": 1 # c\n}"), Ct);

        trailingComma.IsValidJsonc.ShouldBeTrue();
        trailingComma.Error.ShouldBe("The JSON array contains a trailing comma at the end.");
        comment.IsValidJsonc.ShouldBeTrue();
        (comment.Line, comment.Position).ShouldBe((1L, 9L));
        broken.IsValidJsonc.ShouldBeFalse();
    }

    [Fact]
    public async Task A_jsonc_only_exception_keeps_the_json_error()
    {
        var error = await Should.ThrowAsync<JsoncOnlyException>(
            () => JsonTools.FormatAsync(FromText("{\n  \"a\": 1,\n}"), new MemoryStream(), JsonFormatOptions.Pretty, Ct));

        (error.LineNumber, error.BytePositionInLine).ShouldBe((2L, 0L));
        error.InnerException.ShouldBeAssignableTo<JsonException>();
        JsonValidationResult.FromException(error).Describe()
            .ShouldBe("invalid JSON at line 3, position 1: The JSON object contains a trailing comma at the end.");
    }

    [Fact]
    public void Jsonc_only_exception_has_the_standard_constructors()
    {
        var inner = new InvalidOperationException("inner");

        new JsoncOnlyException().Message.ShouldNotBeNullOrEmpty();
        new JsoncOnlyException("message").Message.ShouldBe("message");
        new JsoncOnlyException("message", inner).InnerException.ShouldBeSameAs(inner);
    }

    [Theory]
    [InlineData("// a\n/* b */ ", "The input has only comments, no JSON value.")]
    [InlineData(" \r\n ", "The input is empty.")]
    [InlineData("/* open", "Expected end of comment, but instead reached end of data.")]
    [InlineData("/x", "'/' is an invalid start of a value.")]
    [InlineData("/", "'/' is an invalid start of a value.")]
    public async Task Input_without_a_value_is_described_plainly(string json, string message)
    {
        var result = await JsonConfigurationFile.ReadAsync(FromText(json), Ct);

        result.Problems.ShouldHaveSingleItem().Message.ShouldBe(message);
    }

    [Fact]
    public async Task A_line_separator_in_a_comment_is_left_to_the_parser_to_report()
    {
        var result = await JsonConfigurationFile.ReadAsync(FromText("// a" + (char)0x2028 + "\n{}"), Ct);

        result.Problems.ShouldHaveSingleItem().Message.ShouldBe("Found invalid line or paragraph separator character while reading a comment.");
    }
}
