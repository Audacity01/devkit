namespace DevKit.Cli.Tests;

public sealed class UrlCommandTests
{
    [Fact]
    public async Task Encode_takes_an_argument()
    {
        var result = await CliHarness.RunAsync("url", "encode", "a b&c=d/é");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("a%20b%26c%3Dd%2F%C3%A9\n");
    }

    [Theory]
    [InlineData("caf%C3%A9 au lait\n")]
    [InlineData("caf%C3%A9 au lait\r\n")]
    [InlineData("caf%C3%A9 au lait")]
    public async Task Decode_reads_stdin_and_drops_one_trailing_newline(string stdin)
    {
        var result = await CliHarness.RunWithInputAsync(stdin, "url", "decode");

        result.Stdout.ShouldBe("café au lait\n");
    }

    [Fact]
    public async Task Encode_without_a_value_at_a_terminal_is_a_usage_error()
    {
        var result = await CliHarness.RunAsync("url", "encode");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldStartWith("error: no input: pass the value as an argument, or pipe it to standard input");
    }

    [Fact]
    public async Task Parse_prints_parts_and_decoded_parameters()
    {
        var result = await CliHarness.RunAsync("url", "parse", "https://example.com:8443/search?q=caf%C3%A9+au+lait&page=2#results");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            "Scheme:   https\n" +
            "Host:     example.com\n" +
            "Port:     8443\n" +
            "Path:     /search\n" +
            "Query:    ?q=caf%C3%A9+au+lait&page=2\n" +
            "Fragment: #results\n" +
            "\n" +
            "Query parameters:\n" +
            "  q = café au lait\n" +
            "  page = 2\n");
    }

    [Fact]
    public async Task Parse_can_print_json()
    {
        var result = await CliHarness.RunAsync("url", "parse", "http://localhost/?a=1", "--json");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("""
            {
              "scheme": "http",
              "host": "localhost",
              "port": 80,
              "isDefaultPort": true,
              "path": "/",
              "query": "?a=1",
              "fragment": "",
              "queryParameters": [
                {
                  "name": "a",
                  "value": "1"
                }
              ]
            }

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Parse_rejects_relative_urls()
    {
        var result = await CliHarness.RunAsync("url", "parse", "example.com/path");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe("error: 'example.com/path' is not an absolute URL.\n");
    }

    [Fact]
    public async Task Build_appends_encoded_parameters_before_the_fragment()
    {
        var result = await CliHarness.RunAsync("url", "build", "https://api.test/search#top", "q=dotnet tools", "tag=c#");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("https://api.test/search?q=dotnet%20tools&tag=c%23#top\n");
    }

    [Fact]
    public async Task Build_rejects_malformed_pairs()
    {
        var result = await CliHarness.RunAsync("url", "build", "https://api.test/", "novalue");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: Expected name=value but got 'novalue'.\n");
    }
}
