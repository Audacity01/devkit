using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace DevKit.Cli.Tests;

/// <summary>
/// Keeps the docs honest: the README stays a short front door, every devkit command line in a snippet parses with the
/// real command tree, links and their anchors resolve, the NuGet readme and llms.txt link only to absolute URLs, and the
/// demo GIF stays small.
/// </summary>
public sealed partial class DocsTests
{
    private const string RepositoryUrl = "https://github.com/Audacity01/devkit/blob/main/";
    private const string RawUrl = "https://raw.githubusercontent.com/Audacity01/devkit/main/";

    private static readonly string s_root = typeof(DocsTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "RepositoryRoot").Value!;

    /// <summary>Gets every page a visitor, the NuGet package or a coding assistant reads, relative to the root.</summary>
    public static TheoryData<string> Pages()
    {
        var data = new TheoryData<string>
        {
            "README.md", "CONTRIBUTING.md", "CHANGELOG.md", "SECURITY.md", "src/DevKit.Cli/PACKAGE.md", "llms.txt",
        };
        foreach (var page in Directory.EnumerateFiles(Path.Combine(s_root, "docs"), "*.md").Order(StringComparer.Ordinal))
        {
            data.Add($"docs/{Path.GetFileName(page)}");
        }

        return data;
    }

    /// <summary>Gets the pages with copy-paste snippets that run devkit through dnx or a local tool manifest.</summary>
    public static TheoryData<string> PagesWithSnippets() => new()
    {
        "README.md",
        "src/DevKit.Cli/PACKAGE.md",
        "llms.txt",
        "docs/ci.md",
        "docs/commands.md",
        "docs/config-check.md",
        "docs/config-substitute.md",
        "docs/migrate-from-variable-substitution.md",
    };

    [Fact]
    public void The_readme_is_a_front_door()
    {
        var text = Read("README.md");
        var lines = text.TrimEnd('\n').Split('\n');

        // At most 150 lines; the details live on the pages under docs/.
        lines.Length.ShouldBeLessThanOrEqualTo(150);
        text.ShouldContain("](docs/demo/demo.gif)");
        lines.ShouldContain("## Install");
        lines.ShouldContain("## Use in CI");
        lines.ShouldContain("## Same on every OS");
        text.ShouldContain("--format github");
        text.ShouldContain("--format azure-pipelines");

        // The disclosure of how the tool was built stays on the front page.
        text.ShouldContain("**Provenance:**");
        text.ShouldContain("AI coding assistant");
    }

    [Fact]
    public void The_readme_links_every_docs_page()
    {
        var readme = Read("README.md");

        foreach (var page in Directory.EnumerateFiles(Path.Combine(s_root, "docs"), "*.md"))
        {
            readme.ShouldContain($"](docs/{Path.GetFileName(page)}", Case.Sensitive, $"README.md does not link docs/{Path.GetFileName(page)}.");
        }
    }

    [Fact]
    public void The_demo_gif_is_a_gif_under_one_megabyte()
    {
        var path = Path.Combine(s_root, "docs", "demo", "demo.gif");
        var bytes = File.ReadAllBytes(path);

        Encoding.ASCII.GetString(bytes, 0, 6).ShouldBeOneOf("GIF89a", "GIF87a");
        bytes.Length.ShouldBeLessThan(1_000_000, "Re-record a shorter demo: docs/demo/demo.tape says how.");
        Read("docs/demo/demo.tape").ShouldContain("Output demo.gif");
    }

    [Theory]
    [MemberData(nameof(PagesWithSnippets))]
    public void Every_devkit_command_line_in_a_snippet_parses(string page)
    {
        var commandLines = SnippetCommandLines(Read(page)).ToList();

        commandLines.ShouldNotBeEmpty($"{page} has no `dnx devkit-cli -- ...` or `dotnet devkit ...` line in a code block.");
        commandLines
            .SelectMany(line => ParseProblems(line.Arguments)
                .Select(problem => $"{page}:{line.Number}: devkit {string.Join(' ', line.Arguments)}: {problem}"))
            .ShouldBeEmpty();
    }

    [Fact]
    public void The_devkit_commands_in_the_readme_tables_parse()
    {
        var commands = Read("README.md").Split('\n')
            .Where(line => line.StartsWith('|'))
            .SelectMany(line => CodeSpan().Matches(line).Select(match => match.Value.Trim('`')))
            .Where(code => code.StartsWith("devkit ", StringComparison.Ordinal) && !code.Contains("...", StringComparison.Ordinal))
            .ToList();

        commands.Count.ShouldBeGreaterThanOrEqualTo(5); // the "Same on every OS" table
        commands
            .SelectMany(command => ParseProblems(Words(command["devkit ".Length..])).Select(problem => $"{command}: {problem}"))
            .ShouldBeEmpty();
    }

    [Fact]
    public void An_unknown_option_is_a_problem_even_where_an_argument_would_take_it()
    {
        // `config check` takes any number of patterns, so a misspelt --env-layer parses as a pattern and only fails
        // when the run finds no such file.
        ParseProblems(["config", "check", "**/appsettings*.json", "--env-layers"]).ShouldBeEmpty();
        ParseProblems(["config", "check", "**/appsettings*.json", "--env-layer"])
            .ShouldBe(["'--env-layer' is not an option of this command"]);
        ParseProblems(["config", "check", "**/appsettings*.json", "--format", "gitlab"]).ShouldNotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Links_and_anchors_resolve(string page)
    {
        var directory = Path.GetDirectoryName(Path.Combine(s_root, page))!;
        var failures = new List<string>();

        foreach (var target in LinkTargets(Read(page)))
        {
            var path = target;
            if (target.StartsWith(RepositoryUrl, StringComparison.Ordinal) || target.StartsWith(RawUrl, StringComparison.Ordinal))
            {
                // A link to this repository's main branch must name a file that exists here.
                path = Path.Combine(s_root, target[(target.StartsWith(RawUrl, StringComparison.Ordinal) ? RawUrl : RepositoryUrl).Length..]);
            }
            else if (target.Contains("://", StringComparison.Ordinal) || target.StartsWith("mailto:", StringComparison.Ordinal))
            {
                continue;
            }
            else
            {
                path = target.StartsWith('#') ? Path.Combine(s_root, page) + target : Path.Combine(directory, target);
            }

            var hash = path.IndexOf('#', StringComparison.Ordinal);
            var file = Path.GetFullPath(hash < 0 ? path : path[..hash]);
            if (!File.Exists(file) && !Directory.Exists(file))
            {
                failures.Add($"{page}: {target}: no such file");
            }
            else if (hash >= 0 && file.EndsWith(".md", StringComparison.Ordinal)
                && !Anchors(File.ReadAllText(file)).Contains(path[(hash + 1)..]))
            {
                failures.Add($"{page}: {target}: no heading has that anchor");
            }
        }

        failures.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("src/DevKit.Cli/PACKAGE.md")] // nuget.org shows the package readme away from the repository
    [InlineData("llms.txt")] // read by tools that fetch it on its own
    public void Pages_read_outside_the_repository_link_only_to_absolute_urls(string page)
    {
        var targets = LinkTargets(Read(page)).ToList();

        targets.ShouldNotBeEmpty();
        targets.ShouldAllBe(target => target.StartsWith("https://", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("## Install", "install")]
    [InlineData("### JSON with comments (JSONC)", "json-with-comments-jsonc")]
    [InlineData("### Moving from Audacity01.DevKit", "moving-from-audacity01devkit")]
    [InlineData("## Differences from microsoft/variable-substitution", "differences-from-microsoftvariable-substitution")]
    [InlineData("## `config check` and *more*", "config-check-and-more")]
    [InlineData("## Café, naïve: déjà vu!", "café-naïve-déjà-vu")]
    public void Anchors_follow_GitHubs_rules(string heading, string expected)
    {
        Anchors($"```\n# not a heading\n```\n{heading}\n").ShouldBe([expected]);
    }

    [Fact]
    public void A_repeated_heading_gets_a_numbered_anchor()
    {
        Anchors("## Example\n\n### Example\n\n## Example\n").ShouldBe(["example", "example-1", "example-2"]);
    }

    [Fact]
    public void Shell_words_are_split_as_a_shell_splits_them()
    {
        Words("""config check "**/app settings*.json" 'a b' --format github # a comment""")
            .ShouldBe(["config", "check", "**/app settings*.json", "a b", "--format", "github"]);
        Words("json minify x.json | jq . > out.json").ShouldBe(["json", "minify", "x.json"]);
        Words("""a\ b "c\"d" e;f""").ShouldBe(["a b", "c\"d", "e"]);
    }

    private static string Read(string page) => File.ReadAllText(Path.Combine(s_root, page)).ReplaceLineEndings("\n");

    /// <summary>
    /// Parses <paramref name="arguments"/> with the real command tree, as <c>devkit</c> would, and returns the parse
    /// errors plus any option-like word that an argument took instead.
    /// </summary>
    private static List<string> ParseProblems(string[] arguments)
    {
        var root = DevKitApp.BuildRootCommand(CliHarness.CreateConsole());
        var result = root.Parse(arguments, new ParserConfiguration { ResponseFileTokenReplacer = null });

        return
        [
            .. result.Errors.Select(error => error.Message),
            .. result.CommandResult.Children.OfType<ArgumentResult>()
                .SelectMany(argument => argument.Tokens)
                .Where(token => token.Value.Length > 1 && token.Value[0] == '-' && !char.IsAsciiDigit(token.Value[1]))
                .Select(token => $"'{token.Value}' is not an option of this command"),
        ];
    }

    /// <summary>
    /// Finds the devkit command lines in fenced code blocks: what follows <c>dnx devkit-cli -- </c> (with or without a
    /// version) or <c>dotnet devkit </c>, as far as the shell would pass it to devkit.
    /// </summary>
    private static IEnumerable<(int Number, string[] Arguments)> SnippetCommandLines(string text)
    {
        var inCode = false;
        var number = 0;
        foreach (var line in text.Split('\n'))
        {
            number++;
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
                continue;
            }

            var match = inCode ? DevkitInvocation().Match(line) : Match.Empty;
            if (match.Success && !match.Groups["rest"].Value.Contains('<', StringComparison.Ordinal)
                && !match.Groups["rest"].Value.StartsWith("...", StringComparison.Ordinal))
            {
                yield return (number, Words(match.Groups["rest"].Value));
            }
        }
    }

    /// <summary>Splits a command line into words the way a POSIX shell does, up to the first operator or comment.</summary>
    private static string[] Words(string commandLine)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var inWord = false;
        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (char.IsWhiteSpace(c))
            {
                Flush();
            }
            else if ((!inWord && c == '#') || c is '|' or ';' or '&' or '>' or '<')
            {
                break;
            }
            else if (c == '\\' && i + 1 < commandLine.Length)
            {
                word.Append(commandLine[++i]);
                inWord = true;
            }
            else if (c is '"' or '\'')
            {
                for (i++; i < commandLine.Length && commandLine[i] != c; i++)
                {
                    if (c == '"' && commandLine[i] == '\\' && i + 1 < commandLine.Length && commandLine[i + 1] is '"' or '\\' or '$')
                    {
                        i++;
                    }

                    word.Append(commandLine[i]);
                }

                inWord = true;
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }

        Flush();
        return [.. words];

        void Flush()
        {
            if (inWord)
            {
                words.Add(word.ToString());
                word.Clear();
                inWord = false;
            }
        }
    }

    /// <summary>Gets the targets of the Markdown links and images outside code blocks and code spans.</summary>
    private static IEnumerable<string> LinkTargets(string text) =>
        Link().Matches(CodeSpan().Replace(string.Join('\n', Prose(text)), "``"))
            .Select(match => match.Groups["target"].Value)
            .Concat(AutoLink().Matches(string.Join('\n', Prose(text))).Select(match => match.Groups["target"].Value));

    /// <summary>Gets the anchors GitHub gives the headings of a Markdown page, in order.</summary>
    private static List<string> Anchors(string text)
    {
        var anchors = new List<string>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in Prose(text))
        {
            var heading = Heading().Match(line);
            if (!heading.Success)
            {
                continue;
            }

            // GitHub lower-cases the text, drops punctuation except '-' and '_', and turns each space into '-'.
            var title = Link().Replace(heading.Groups["title"].Value, "${text}");
            var slug = new StringBuilder();
            foreach (var c in title.Trim().ToLowerInvariant())
            {
                var category = char.GetUnicodeCategory(c);
                if (c == ' ')
                {
                    slug.Append('-');
                }
                else if (c is '-' or '_' || char.IsLetterOrDigit(c) || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
                {
                    slug.Append(c);
                }
            }

            var anchor = slug.ToString();
            var count = seen.GetValueOrDefault(anchor);
            seen[anchor] = count + 1;
            anchors.Add(count == 0 ? anchor : $"{anchor}-{count}");
        }

        return anchors;
    }

    /// <summary>Gets the lines outside fenced code blocks.</summary>
    private static IEnumerable<string> Prose(string text)
    {
        var inCode = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
            }
            else if (!inCode)
            {
                yield return line;
            }
        }
    }

    [GeneratedRegex(@"(dnx devkit-cli(@\S+)? -- |dotnet devkit )(?<rest>.*)$")]
    private static partial Regex DevkitInvocation();

    [GeneratedRegex(@"!?\[(?<text>[^\]\n]*)\]\((?<target>[^)\s]+)(\s+""[^""]*"")?\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<(?<target>https?://[^>\s]+)>")]
    private static partial Regex AutoLink();

    [GeneratedRegex("`[^`\n]*`")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"^#{1,6} +(?<title>.*?)( +#+)? *$")]
    private static partial Regex Heading();
}
