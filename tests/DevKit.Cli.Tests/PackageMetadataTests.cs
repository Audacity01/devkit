using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevKit.Cli.Tests;

/// <summary>
/// Pins what nuget.org shows for the tool: the package ID and command name, the icon, the description and tags that
/// lead with the CI config use case, and the install commands in the docs.
/// </summary>
public sealed partial class PackageMetadataTests
{
    private static readonly string s_root = typeof(PackageMetadataTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "RepositoryRoot").Value!;

    private static readonly string s_projectDirectory = Path.Combine(s_root, "src", "DevKit.Cli");

    private static readonly XElement s_project = XElement.Load(Path.Combine(s_projectDirectory, "DevKit.Cli.csproj"));

    // The CI config use case comes first, ahead of the tags for individual commands.
    private static readonly string[] s_leadingTags =
        ["appsettings", "variable-substitution", "github-actions", "azure-devops", "jsonc", "ci", "cross-platform"];

    [Fact]
    public void The_package_is_devkit_cli_and_installs_the_devkit_command()
    {
        Property("PackageId").ShouldBe("devkit-cli");
        Property("ToolCommandName").ShouldBe("devkit");
        Property("AssemblyName").ShouldBe("devkit");
    }

    [Fact]
    public void The_description_leads_with_config_files_in_CI()
    {
        var description = Property("Description");
        var firstSentence = description[..description.IndexOf(':', StringComparison.Ordinal)];

        firstSentence.ShouldContain("appsettings.json");
        firstSentence.ShouldContain("CI");
        description.ShouldContain("Windows, Linux and macOS");
        description.Length.ShouldBeLessThanOrEqualTo(4000); // nuget.org's limit
    }

    [Fact]
    public void The_tags_lead_with_the_CI_config_use_case()
    {
        var tags = Property("PackageTags").Split(';');

        tags[..s_leadingTags.Length].ShouldBe(s_leadingTags);
        tags.ShouldBeUnique();
        tags.ShouldAllBe(tag => TagPattern().IsMatch(tag));
    }

    [Fact]
    public void The_icon_is_packed_at_the_package_root()
    {
        Property("PackageIcon").ShouldBe("icon.png");
        s_project.Elements("ItemGroup").Elements("None").ShouldContain(item =>
            (string?)item.Attribute("Include") == "icon.png"
            && (string?)item.Attribute("Pack") == "true"
            && (string?)item.Attribute("PackagePath") == "");
    }

    [Fact]
    public void The_committed_icon_has_the_pixels_its_renderer_draws()
    {
        var path = Path.Combine(s_projectDirectory, "icon.png");
        var expected = PackageIcon.Render();

        if (Environment.GetEnvironmentVariable("DEVKIT_UPDATE_SNAPSHOTS") == "1" && !HasPixels(path, expected))
        {
            File.WriteAllBytes(path, PackageIcon.EncodePng(expected, PackageIcon.Size, PackageIcon.Size));
        }

        var (width, height, rgba) = PackageIcon.DecodePng(File.ReadAllBytes(path));
        width.ShouldBe(128);
        height.ShouldBe(128);
        rgba.AsSpan().SequenceEqual(expected).ShouldBeTrue(
            $"{path} differs from what PackageIcon draws. If the drawing changed on purpose, run the tests with DEVKIT_UPDATE_SNAPSHOTS=1.");
    }

    [Fact]
    public void The_icon_has_transparent_corners_an_opaque_tile_and_both_colours()
    {
        var rgba = PackageIcon.Render();
        int Alpha(int x, int y) => rgba[(((y * PackageIcon.Size) + x) * 4) + 3];
        var opaqueColours = Enumerable.Range(0, PackageIcon.Size * PackageIcon.Size)
            .Where(i => rgba[(i * 4) + 3] == 255)
            .Select(i => $"#{rgba[i * 4]:X2}{rgba[(i * 4) + 1]:X2}{rgba[(i * 4) + 2]:X2}")
            .ToHashSet();

        Alpha(0, 0).ShouldBe(0);
        Alpha(127, 127).ShouldBe(0);
        Alpha(64, 0).ShouldBe(255);
        Alpha(0, 64).ShouldBe(255);
        opaqueColours.ShouldContain("#0F172A"); // the tile
        opaqueColours.ShouldContain("#5EEAD4"); // the monogram
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    [InlineData((byte)3)]
    [InlineData((byte)4)]
    public void Png_files_round_trip_with_every_row_filter(byte filter)
    {
        var rgba = PackageIcon.Render();

        var (width, height, decoded) = PackageIcon.DecodePng(PackageIcon.EncodePng(rgba, PackageIcon.Size, PackageIcon.Size, filter));

        (width, height).ShouldBe((PackageIcon.Size, PackageIcon.Size));
        decoded.AsSpan().SequenceEqual(rgba).ShouldBeTrue();
    }

    [Fact]
    public void A_damaged_png_is_rejected()
    {
        var png = PackageIcon.EncodePng(PackageIcon.Render(), PackageIcon.Size, PackageIcon.Size);
        png[20] ^= 1; // inside the IHDR chunk, so its CRC no longer matches

        Should.Throw<InvalidDataException>(() => PackageIcon.DecodePng(png)).Message.ShouldBe("The IHDR chunk has a bad CRC.");
        Should.Throw<InvalidDataException>(() => PackageIcon.DecodePng([.. "GIF89a"u8])).Message.ShouldBe("Not a PNG file.");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("src/DevKit.Cli/PACKAGE.md")]
    [InlineData("docs/commands.md")]
    [InlineData("llms.txt")]
    public void The_docs_install_devkit_cli(string file)
    {
        var text = File.ReadAllText(Path.Combine(s_root, file));

        text.ShouldContain("dotnet tool install -g devkit-cli");
        text.ShouldContain("dnx devkit-cli");
        text.ShouldContain("dotnet tool install devkit-cli"); // a local tool manifest

        // The old ID may appear where the docs explain the rename, but nothing installs or runs it any more.
        OldIdInstall().Matches(text).Select(match => match.Value).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("src/DevKit.Cli/PACKAGE.md")]
    [InlineData("CHANGELOG.md")]
    [InlineData(".github/workflows/release.yml")]
    [InlineData("llms.txt")]
    [InlineData("docs/ci.md")]
    [InlineData("docs/commands.md")]
    [InlineData("docs/config-check.md")]
    [InlineData("docs/config-substitute.md")]
    [InlineData("docs/migrate-from-variable-substitution.md")]
    public void The_docs_pass_devkit_arguments_to_dnx_after_a_double_dash(string file)
    {
        var text = File.ReadAllText(Path.Combine(s_root, file));

        // dnx reads its own options anywhere on the line: `dnx devkit-cli --version` is a dnx usage error, and
        // `dnx devkit-cli uuid --version 7` looks for version 7 of the package. Only what follows "--" reaches devkit.
        text.ShouldContain("dnx devkit-cli");
        DnxWithoutDoubleDash().Matches(text).Select(match => match.Value).ShouldBeEmpty();
    }

    private static string Property(string name) =>
        s_project.Elements("PropertyGroup").Elements(name).ShouldHaveSingleItem().Value;

    private static bool HasPixels(string path, byte[] expected)
    {
        try
        {
            return PackageIcon.DecodePng(File.ReadAllBytes(path)).Rgba.AsSpan().SequenceEqual(expected);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    // nuget.org splits tags on spaces, commas and semicolons; keep them lowercase words joined by hyphens.
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"(tool (install|update|exec|execute)|dnx)[^\n`]*Audacity01\.DevKit", RegexOptions.IgnoreCase)]
    private static partial Regex OldIdInstall();

    // `dnx devkit-cli` or `dnx devkit-cli@<version>` followed by an argument other than "--".
    [GeneratedRegex(@"dnx devkit-cli(@[^\s`]+)? +(?!--(\s|`|$))[^\s`]+")]
    private static partial Regex DnxWithoutDoubleDash();
}
