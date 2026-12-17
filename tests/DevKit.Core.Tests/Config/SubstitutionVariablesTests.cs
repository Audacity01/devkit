using DevKit.Core.Config;

namespace DevKit.Core.Tests.Config;

public sealed class SubstitutionVariablesTests
{
    [Theory]
    [InlineData("a", new[] { "a" })]
    [InlineData("a.b", new[] { "a", "b" })]
    [InlineData("a:b", new[] { "a", "b" })]
    [InlineData("a__b", new[] { "a", "b" })]
    [InlineData("x.y:z__w", new[] { "x", "y", "z", "w" })]
    [InlineData("a_b", new[] { "a_b" })]
    [InlineData("a___b", new[] { "a", "_b" })]
    [InlineData("a____b", new[] { "a", "", "b" })]
    [InlineData("__a", new[] { "", "a" })]
    [InlineData("a_", new[] { "a_" })]
    [InlineData("a.", new[] { "a", "" })]
    [InlineData("Items.0.Name", new[] { "Items", "0", "Name" })]
    [InlineData("", new[] { "" })]
    public void Splits_names_at_dots_colons_and_double_underscores_as_dotnet_does(string name, string[] expected)
    {
        SubstitutionVariables.SplitKeyPath(name).ShouldBe(expected);
    }

    [Theory]
    [InlineData("system.debug", true)]
    [InlineData("SYSTEM.DEBUG", true)]
    [InlineData("System__Debug", true)]
    [InlineData("runner.temp", true)]
    [InlineData("Runner:Temp", true)]
    [InlineData("common.testresultsdirectory", true)]
    [InlineData("azure_http_user_agent", true)]
    [InlineData("AZURE_HTTP_USER_AGENT_VALUE", true)]
    [InlineData("system", false)]
    [InlineData("systemx.debug", false)]
    [InlineData("RUNNER_TEMP", false)]
    [InlineData("Logging.LogLevel.System", false)]
    [InlineData("ConnectionStrings__Default", false)]
    public void Ignores_the_variables_ci_systems_set_for_themselves(string name, bool expected)
    {
        SubstitutionVariables.IsIgnored(name).ShouldBe(expected);
    }

    [Fact]
    public void Counts_the_variables_it_can_substitute()
    {
        var variables = SubstitutionVariables.Create(new Dictionary<string, string>
        {
            ["system.debug"] = "true",
            ["ConnectionStrings__Default"] = "x",
            ["PATH"] = "/usr/bin",
        });

        variables.Count.ShouldBe(2);
    }

    [Fact]
    public void Config_substitution_exception_has_the_standard_constructors()
    {
        var inner = new InvalidOperationException("inner");

        new ConfigSubstitutionException().Message.ShouldNotBeNullOrEmpty();
        new ConfigSubstitutionException("message").Message.ShouldBe("message");
        new ConfigSubstitutionException("message", inner).InnerException.ShouldBeSameAs(inner);
    }

    [Fact]
    public void Rejects_null_arguments()
    {
        Should.Throw<ArgumentNullException>(() => SubstitutionVariables.Create(null!));
        Should.Throw<ArgumentNullException>(() => SubstitutionVariables.SplitKeyPath(null!));
        Should.Throw<ArgumentNullException>(() => SubstitutionVariables.IsIgnored(null!));
        Should.Throw<ArgumentNullException>(() => JsonSubstitution.Substitute(null!, SubstitutionVariables.Create([])));
        Should.Throw<ArgumentNullException>(() => JsonSubstitution.Substitute("{}", null!));
        Should.Throw<ArgumentNullException>(() => JsonSubstitution.GuessOtherFormat(null!, ""));
        Should.Throw<ArgumentNullException>(() => JsonSubstitution.GuessOtherFormat("a.json", null!));
    }
}
