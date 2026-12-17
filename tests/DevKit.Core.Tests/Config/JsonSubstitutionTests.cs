using System.Text.Json;
using System.Text.Json.Nodes;
using DevKit.Core.Config;

namespace DevKit.Core.Tests.Config;

public sealed class JsonSubstitutionTests
{
    private static JsonSubstitutionResult Substitute(string json, params (string Name, string Value)[] variables) =>
        JsonSubstitution.Substitute(
            json, SubstitutionVariables.Create(variables.Select(v => new KeyValuePair<string, string>(v.Name, v.Value))));

    [Theory]
    [InlineData("ConnectionStrings.Default")]
    [InlineData("ConnectionStrings__Default")]
    [InlineData("ConnectionStrings:Default")]
    public void Dots_double_underscores_and_colons_all_separate_keys(string name)
    {
        var result = Substitute("""{"ConnectionStrings": {"Default": "dev", "Other": "x"}}""", (name, "prod"));

        result.Text.ShouldBe("""{"ConnectionStrings": {"Default": "prod", "Other": "x"}}""");
        result.Keys.ShouldBe([new SubstitutedKey("ConnectionStrings.Default", name)]);
    }

    [Theory]
    [InlineData("ConnectionStrings:Default")]
    [InlineData("ConnectionStrings.Default")]
    [InlineData("ConnectionStrings__Default")]
    public void A_key_spelled_with_separators_in_the_file_matches_too(string key)
    {
        var result = Substitute($$"""{"{{key}}": "dev"}""", ("ConnectionStrings__Default", "prod"));

        result.Text.ShouldBe($$"""{"{{key}}": "prod"}""");
        result.Keys.ShouldBe([new SubstitutedKey(key, "ConnectionStrings__Default")]);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("ConnectionStrings.Other")]
    [InlineData("ConnectionStrings.Default.Deeper")]
    [InlineData("Items.2")]
    [InlineData("Items.0.Missing")]
    [InlineData("Items.-1")]
    [InlineData("connectionstrings.default")]
    public void No_key_is_ever_added(string name)
    {
        const string Json = """{"ConnectionStrings": {"Default": "dev"}, "Items": [{"Name": "a"}, {"Name": "b"}]}""";

        var result = Substitute(Json, (name, "new"));

        result.Text.ShouldBe(Json);
        result.Keys.ShouldBeEmpty();
        result.IsChanged.ShouldBeFalse();
    }

    [Fact]
    public void Array_items_are_keys_numbered_from_zero()
    {
        var result = Substitute(
            """{"Items": [{"Name": "a"}, {"Name": "b"}], "Ports": [80, 443]}""",
            ("Items.1.Name", "z"),
            ("Ports__0", "8080"));

        result.Text.ShouldBe("""{"Items": [{"Name": "a"}, {"Name": "z"}], "Ports": [8080, 443]}""");
        result.Keys.Select(key => key.Key).ShouldBe(["Items.1.Name", "Ports.0"]);
    }

    [Fact]
    public void A_whole_array_item_can_be_replaced_with_json()
    {
        var result = Substitute("""{"Items": [{"Name": "a"}, {"Name": "b"}]}""", ("Items.0", """{"Name": "x", "On": true}"""));

        result.Text.ShouldBe("""{"Items": [{"Name":"x","On":true}, {"Name": "b"}]}""");
    }

    [Theory]
    // A string stays a string, whatever the value looks like.
    [InlineData("\"old\"", "5", "\"5\"")]
    [InlineData("\"old\"", "true", "\"true\"")]
    [InlineData("\"old\"", "{\"a\":1}", "\"{\\\"a\\\":1}\"")]
    [InlineData("\"old\"", "", "\"\"")]
    // A number takes a JSON number, written as given (without surrounding spaces); anything else becomes a string.
    [InlineData("1", "42", "42")]
    [InlineData("1", "-1.5e3", "-1.5e3")]
    [InlineData("1", " 7 ", "7")]
    [InlineData("1", "0.10", "0.10")]
    [InlineData("1", "12345678901234567890", "12345678901234567890")]
    [InlineData("1", "abc", "\"abc\"")]
    [InlineData("1", "", "\"\"")]
    [InlineData("1", "0x10", "\"0x10\"")]
    [InlineData("1", "+5", "\"+5\"")]
    [InlineData("1", "007", "\"007\"")]
    [InlineData("1", "1.", "\"1.\"")]
    [InlineData("1", "Infinity", "\"Infinity\"")]
    // A boolean takes exactly true or false; anything else becomes a string.
    [InlineData("false", "true", "true")]
    [InlineData("true", "false", "false")]
    [InlineData("true", "True", "\"True\"")]
    [InlineData("true", "yes", "\"yes\"")]
    [InlineData("true", "1", "\"1\"")]
    // null, an object or an array takes any JSON value, written on one line; anything else becomes a string.
    [InlineData("null", "{\"a\": 1}", "{\"a\":1}")]
    [InlineData("null", "5", "5")]
    [InlineData("null", "null", "null")]
    [InlineData("null", "abc", "\"abc\"")]
    [InlineData("{\"x\": 1}", "[1, 2]", "[1,2]")]
    [InlineData("{\"x\": 1}", "\"quoted\"", "\"quoted\"")]
    [InlineData("{\"x\": 1}", "not json", "\"not json\"")]
    [InlineData("{\"x\": 1}", "{\"a\": 1,}", "\"{\\\"a\\\": 1,}\"")]
    [InlineData("[1]", "  [ ]  ", "[]")]
    [InlineData("[1]", "{\"a\": \"é<>\"}", "{\"a\":\"é<>\"}")]
    public void The_value_keeps_the_type_the_key_has_in_the_file(string fileValue, string value, string expected)
    {
        var result = Substitute($$"""{"k": {{fileValue}}}""", ("k", value));

        result.Text.ShouldBe($$"""{"k": {{expected}}}""");
    }

    [Theory]
    [InlineData("say \"hi\"")]
    [InlineData("C:\\temp\\new")]
    [InlineData("line 1\nline 2\r\n\ttabbed")]
    [InlineData("Zoë, café, 東京, 🚀")]
    [InlineData("<script>&'</script>")]
    [InlineData("\u0001\u001f\u007f\u2028")]
    public void A_string_value_is_escaped_so_the_file_reads_back_the_same_text(string value)
    {
        var result = Substitute("""{"k": "old"}""", ("k", value));

        JsonNode.Parse(result.Text)!["k"]!.GetValue<string>().ShouldBe(value);
    }

    [Fact]
    public void Non_ascii_text_is_written_as_it_is()
    {
        var result = Substitute("""{"k": "old"}""", ("k", "Zoë <b>"));

        result.Text.ShouldBe("""{"k": "Zoë <b>"}""");
    }

    [Fact]
    public void Only_the_replaced_values_change()
    {
        const string Json =
            "// top comment\r\n" +
            "{\r\n" +
            "    /* block */ \"ConnectionStrings\": {\r\n" +
            "        \"Default\":   \"dev\" , // trailing comment\r\n" +
            "    },\r\n" +
            "  \"Port\":8080,\"Enabled\" :false,\r\n" +
            "\t\"Untouched\": [ 1,2 , ],\r\n" +
            "}\r\n";

        var result = Substitute(Json, ("ConnectionStrings__Default", "prod"), ("Port", "9090"), ("Enabled", "true"));

        result.Text.ShouldBe(
            "// top comment\r\n" +
            "{\r\n" +
            "    /* block */ \"ConnectionStrings\": {\r\n" +
            "        \"Default\":   \"prod\" , // trailing comment\r\n" +
            "    },\r\n" +
            "  \"Port\":9090,\"Enabled\" :true,\r\n" +
            "\t\"Untouched\": [ 1,2 , ],\r\n" +
            "}\r\n");
        result.IsChanged.ShouldBeTrue();
    }

    [Fact]
    public void A_replaced_object_loses_the_comments_inside_it_and_keeps_those_around_it()
    {
        const string Json = """
            {
              // before
              "Section": { /* inside */ "a": 1 }, // after
              "Other": 2
            }
            """;

        var result = Substitute(Json, ("Section", """{"b": [true]}"""));

        result.Text.ShouldBe("""
            {
              // before
              "Section": {"b":[true]}, // after
              "Other": 2
            }
            """);
    }

    [Fact]
    public void A_string_with_escapes_is_replaced_whole()
    {
        var result = Substitute("""{"k": "a\"b\\c\u00e9", "n": 1}""", ("k", "x"));

        result.Text.ShouldBe("""{"k": "x", "n": 1}""");
    }

    [Fact]
    public void A_variable_for_an_object_replaces_it_and_variables_inside_it_are_not_used()
    {
        var result = Substitute(
            """{"Logging": {"LogLevel": {"Default": "Information"}}}""",
            ("Logging", """{"Console": false}"""),
            ("Logging.LogLevel.Default", "Warning"));

        result.Text.ShouldBe("""{"Logging": {"Console":false}}""");
        result.Keys.ShouldBe([new SubstitutedKey("Logging", "Logging")]);
    }

    [Fact]
    public void A_key_set_twice_in_the_file_is_replaced_both_times_and_listed_once()
    {
        var result = Substitute("""{"a": 1, "a": 2, "b": {"c": 3}, "b.c": 4}""", ("a", "5"), ("b.c", "6"));

        result.Text.ShouldBe("""{"a": 5, "a": 5, "b": {"c": 6}, "b.c": 6}""");
        result.Keys.Select(key => key.Key).ShouldBe(["a", "b.c"]);
    }

    [Fact]
    public void Keys_are_listed_as_the_file_spells_them_in_document_order()
    {
        var result = Substitute(
            """{"z": 1, "Logging:LogLevel:Default": "x", "Items": [{"Name": "a"}]}""",
            ("Items.0.Name", "b"),
            ("Logging__LogLevel__Default", "y"),
            ("z", "2"));

        result.Keys.ShouldBe(
        [
            new SubstitutedKey("z", "z"),
            new SubstitutedKey("Logging:LogLevel:Default", "Logging__LogLevel__Default"),
            new SubstitutedKey("Items.0.Name", "Items.0.Name"),
        ]);
    }

    [Fact]
    public void A_matched_key_whose_value_is_already_right_is_listed_but_changes_nothing()
    {
        var result = Substitute("""{"Port": 8080, "Name": "web"}""", ("Port", "8080"), ("Name", "web"));

        result.Keys.Count.ShouldBe(2);
        result.IsChanged.ShouldBeFalse();
        result.Text.ShouldBe("""{"Port": 8080, "Name": "web"}""");
    }

    [Fact]
    public void Two_variables_with_different_values_for_one_key_are_an_error_that_names_them_but_not_their_values()
    {
        var ex = Should.Throw<ConfigSubstitutionException>(() => Substitute(
            """{"A": {"B": 0}}""", ("A__B", "first-secret"), ("A.B", "second-secret"), ("A:B", "first-secret")));

        ex.Message.ShouldBe("The variables 'A.B', 'A:B' and 'A__B' name the same key, 'A.B', with different values; set only one of them.");
        ex.Message.ShouldNotContain("secret");
    }

    [Fact]
    public void Two_variables_for_one_key_with_the_same_value_are_fine()
    {
        var result = Substitute("""{"A": {"B": 0}}""", ("A__B", "1"), ("A.B", "1"));

        result.Text.ShouldBe("""{"A": {"B": 1}}""");
        result.Keys.ShouldBe([new SubstitutedKey("A.B", "A.B")]);
    }

    [Fact]
    public void Variables_that_differ_only_for_a_key_the_file_lacks_are_not_an_error()
    {
        var result = Substitute("""{"Other": 0}""", ("A__B", "1"), ("A.B", "2"));

        result.Keys.ShouldBeEmpty();
    }

    [Fact]
    public void CI_variables_are_not_substituted()
    {
        var result = Substitute(
            """{"system": {"debug": "no"}, "Runner": {"Temp": "x"}, "common": {"x": 1}, "azure_http_user_agent": "a"}""",
            ("system.debug", "true"),
            ("Runner__Temp", "/tmp"),
            ("common.x", "2"),
            ("azure_http_user_agent", "b"));

        result.Keys.ShouldBeEmpty();
    }

    [Fact]
    public void A_root_array_has_index_keys_and_a_root_value_has_none()
    {
        Substitute("""[{"Name": "a"}]""", ("0.Name", "b")).Text.ShouldBe("""[{"Name": "b"}]""");
        Substitute("\"text\"", ("text", "x")).Keys.ShouldBeEmpty();
        Substitute("42", ("0", "x")).Keys.ShouldBeEmpty();
    }

    [Fact]
    public void A_variable_for_a_key_inside_a_string_value_matches_nothing()
    {
        var result = Substitute("""{"a": "text"}""", ("a.0", "x"));

        result.Keys.ShouldBeEmpty();
    }

    [Fact]
    public void Escaped_and_non_ascii_key_names_match_by_their_text()
    {
        var result = Substitute("""{"a\u002Eb": 1, "Größe": "M"}""", ("a.b", "2"), ("Größe", "L"));

        result.Text.ShouldBe("""{"a\u002Eb": 2, "Größe": "L"}""");
    }

    [Fact]
    public void A_name_with_an_escaped_unpaired_surrogate_is_skipped()
    {
        var result = Substitute("""{"\uD800": {"a": 1}, "a": 1}""", ("a", "2"));

        result.Text.ShouldBe("""{"\uD800": {"a": 1}, "a": 2}""");
    }

    [Fact]
    public void A_json_value_that_cannot_be_written_as_text_becomes_a_string()
    {
        var result = Substitute("""{"k": null}""", ("k", "\"\\uD800\""));

        JsonNode.Parse(result.Text)!["k"]!.GetValue<string>().ShouldBe("\"\\uD800\"");
    }

    [Fact]
    public void A_value_that_is_not_valid_unicode_is_an_error_that_does_not_show_it()
    {
        var ex = Should.Throw<ConfigSubstitutionException>(() => Substitute("""{"k": "old"}""", ("k", "secret\uD800")));

        ex.Message.ShouldBe("The value of 'k' is not valid Unicode text: it has an unpaired surrogate.");
    }

    [Fact]
    public void Deeply_nested_keys_are_found()
    {
        var keys = Enumerable.Range(0, 60).Select(i => $"k{i}").ToArray();
        var json = string.Concat(keys.Select(key => $$"""{"{{key}}": """)) + "0" + new string('}', keys.Length);

        var result = Substitute(json, (string.Join("__", keys), "1"));

        result.Text.ShouldBe(json[..^(keys.Length + 1)] + "1" + new string('}', keys.Length));
    }

    [Theory]
    [InlineData("", "The input is empty.")]
    [InlineData("// only a comment", "The input has only comments, no JSON value.")]
    [InlineData("{\"a\": \"x\"", "Expected depth to be zero at the end of the JSON payload.")]
    [InlineData("{\"a\" 1}", "'1' is invalid after a property name.")]
    public void Text_that_is_not_jsonc_is_an_error(string text, string message)
    {
        var ex = Should.Throw<JsonException>(() => Substitute(text, ("a", "1")));

        ex.Message.ShouldStartWith(message);
    }

    [Theory]
    [InlineData("Web.config", "<configuration/>", "XML")]
    [InlineData("app.XML", "x", "XML")]
    [InlineData("settings.txt", "  \n<?xml version=\"1.0\"?>", "XML")]
    [InlineData("deploy.yml", "a: b", "YAML")]
    [InlineData("deploy.YAML", "<odd>", "YAML")]
    [InlineData("appsettings.json", "{ broken", null)]
    [InlineData("notes.txt", "a: b", null)]
    public void Guesses_the_other_formats_the_action_handled(string path, string text, string? expected)
    {
        JsonSubstitution.GuessOtherFormat(path, text).ShouldBe(expected);
    }
}
