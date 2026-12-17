// Ported from src/Tests/jsonVariableSubstitution.test.ts in microsoft/variable-substitution
// (https://github.com/microsoft/variable-substitution, commit 8c51fbd), MIT License, Copyright (c) Microsoft Corporation.
// See THIRD-PARTY-NOTICES.md. The document and the variables are the original test's; the original object literal is
// written here as the JSON text that a config file would hold.

using System.Text.Json.Nodes;
using DevKit.Core.Config;

namespace DevKit.Core.Tests.Config;

/// <summary>
/// The JSON test suite of the archived <c>microsoft/variable-substitution</c> GitHub Action, so that
/// <c>devkit config substitute</c> stays a drop-in replacement for its JSON files.
/// </summary>
public sealed class JsonSubstitutionParityTests
{
    private const string Document = """
        {
            "User.Profile": "do_not_replace",
            "data": {
                "ConnectionString" : "connect_string",
                "userName": "name",
                "password": "pass"
            },
            "&pl": {
                "ch@r@cter.k^y": "v@lue"
            },
            "system": {
                "debug" : "no_change"
            },
            "user.profile": {
                "name.first" : "fname"
            },
            "constructor.name": "myconstructorname",
            "constructor": {
                "name": "myconstructorname",
                "valueOf": "myconstructorvalue"
            },
            "profile": {
                "users": ["arjgupta", "raagra", "muthuk"],
                "preimum_level": {
                    "arjgupta": "V1",
                    "raagra": "V2",
                    "muthuk": {
                        "type": "V3"
                    }
                },
                "enabled": true,
                "version": 2,
                "somefloat": 2.3456
            }
        }
        """;

    private static readonly Dictionary<string, string> s_variables = new()
    {
        ["system.debug"] = "true",
        ["data.ConnectionString"] = "database_connection",
        ["data.userName"] = "db_admin",
        ["data.password"] = "db_pass",
        ["&pl.ch@r@cter.k^y"] = "*.config",
        ["build.sourceDirectory"] = "DefaultWorkingDirectory",
        ["user.profile.name.first"] = "firstName",
        ["user.profile"] = "replace_all",
        ["constructor.name"] = "newConstructorName",
        ["constructor.valueOf"] = "constructorNewValue",
        ["profile.users"] = """["suaggar","rok","asranja", "chaitanya"]""",
        ["profile.enabled"] = "false",
        ["profile.version"] = "1173",
        ["profile.somefloat"] = "97.75",
        ["profile.preimum_level"] = """{"suaggar": "V4", "rok": "V5", "asranja": { "type" : "V6"}}""",
    };

    private static readonly JsonSubstitutionResult s_result =
        JsonSubstitution.Substitute(Document, SubstitutionVariables.Create(s_variables));

    private static readonly JsonNode s_json = JsonNode.Parse(s_result.Text)!;

    [Fact]
    public void Should_substitute()
    {
        s_result.Keys.ShouldNotBeEmpty();
        s_result.IsChanged.ShouldBeTrue();
    }

    [Fact]
    public void Validate_simple_string_change()
    {
        Value("data", "ConnectionString").ShouldBe("database_connection");
        Value("data", "userName").ShouldBe("db_admin");
        Value("data", "password").ShouldBe("db_pass");
    }

    [Fact]
    public void Validate_system_variable_elimination()
    {
        Value("system", "debug").ShouldBe("no_change");
    }

    [Fact]
    public void Validate_special_variables()
    {
        Value("&pl", "ch@r@cter.k^y").ShouldBe("*.config");
    }

    [Fact]
    public void Validate_case_sensitive_variables()
    {
        Value("User.Profile").ShouldBe("do_not_replace");
    }

    [Fact]
    public void Validate_inbuilt_JSON_attributes_substitution()
    {
        Value("constructor.name").ShouldBe("newConstructorName");
        Value("constructor", "name").ShouldBe("newConstructorName");
        Value("constructor", "valueOf").ShouldBe("constructorNewValue");
    }

    [Fact]
    public void Validate_array_object()
    {
        var users = s_json["profile"]!["users"]!.AsArray();

        users.Count.ShouldBe(4);
        users.Select(user => user!.GetValue<string>()).ShouldBe(["suaggar", "rok", "asranja", "chaitanya"]);
    }

    [Fact]
    public void Validate_boolean()
    {
        s_json["profile"]!["enabled"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public void Validate_number_float()
    {
        s_json["profile"]!["somefloat"]!.GetValue<double>().ShouldBe(97.75);
    }

    [Fact]
    public void Validate_number_int()
    {
        s_json["profile"]!["version"]!.GetValue<int>().ShouldBe(1173);
    }

    [Fact]
    public void Validate_object()
    {
        var expected = JsonNode.Parse("""{"suaggar": "V4", "rok": "V5", "asranja": { "type" : "V6"}}""");

        JsonNode.DeepEquals(s_json["profile"]!["preimum_level"], expected).ShouldBeTrue();
    }

    // Not asserted by the original suite, but what the action does: a variable that names an object replaces it whole
    // (as a string here, since "replace_all" is not JSON), and the variable for a key inside it is not used.
    [Fact]
    public void A_variable_that_names_an_object_replaces_it_whole()
    {
        Value("user.profile").ShouldBe("replace_all");
        s_result.Keys.ShouldNotContain(key => key.Variable == "user.profile.name.first");
    }

    private static string Value(params string[] keys)
    {
        var node = s_json;
        foreach (var key in keys)
        {
            node = node[key]!;
        }

        return node.GetValue<string>();
    }
}
