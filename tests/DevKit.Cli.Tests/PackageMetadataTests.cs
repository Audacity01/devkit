using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevKit.Cli.Tests;

/// <summary>Pins the tool's package ID and command name, and the install commands in the docs.</summary>
public sealed partial class PackageMetadataTests
{
    private static readonly string s_root = typeof(PackageMetadataTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "RepositoryRoot").Value!;

    private static readonly string s_projectDirectory = Path.Combine(s_root, "src", "DevKit.Cli");

    private static readonly XElement s_project = XElement.Load(Path.Combine(s_projectDirectory, "DevKit.Cli.csproj"));

    [Fact]
    public void The_package_is_devkit_cli_and_installs_the_devkit_command()
    {
        Property("PackageId").ShouldBe("devkit-cli");
        Property("ToolCommandName").ShouldBe("devkit");
        Property("AssemblyName").ShouldBe("devkit");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("src/DevKit.Cli/PACKAGE.md")]
    public void The_docs_install_devkit_cli(string file)
    {
        var text = File.ReadAllText(Path.Combine(s_root, file));

        text.ShouldContain("dotnet tool install -g devkit-cli");
        text.ShouldContain("dnx devkit-cli");
        text.ShouldContain("dotnet tool install devkit-cli"); // a local tool manifest

        // The old ID may appear where the docs explain the rename, but nothing installs or runs it any more.
        OldIdInstall().Matches(text).Select(match => match.Value).ShouldBeEmpty();
    }

    private static string Property(string name) =>
        s_project.Elements("PropertyGroup").Elements(name).ShouldHaveSingleItem().Value;

    [GeneratedRegex(@"(tool (install|update|exec|execute)|dnx)[^\n`]*Audacity01\.DevKit", RegexOptions.IgnoreCase)]
    private static partial Regex OldIdInstall();
}
