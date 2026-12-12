using DevKit.Core.Urls;

namespace DevKit.Core.Tests.Urls;

public sealed class UrlToolsTests
{
    [Theory]
    [InlineData("hello world", "hello%20world")]
    [InlineData("a&b=c/d?e#f", "a%26b%3Dc%2Fd%3Fe%23f")]
    [InlineData("café ☕", "caf%C3%A9%20%E2%98%95")]
    [InlineData("unreserved-._~", "unreserved-._~")]
    [InlineData("", "")]
    public void Encodes_and_decodes(string plain, string encoded)
    {
        UrlTools.Encode(plain).ShouldBe(encoded);
        UrlTools.Decode(encoded).ShouldBe(plain);
    }

    [Theory]
    [InlineData("100%", "100%")]
    [InlineData("%zz", "%zz")]
    [InlineData("a+b", "a+b")]
    public void Decode_leaves_invalid_escapes_and_plus_signs_alone(string input, string expected)
    {
        UrlTools.Decode(input).ShouldBe(expected);
    }

    [Fact]
    public void Parses_an_absolute_url()
    {
        var parts = UrlTools.Parse("https://example.com:8443/a%20b/c?q=caf%C3%A9+au+lait&flag&empty=#top");

        parts.Scheme.ShouldBe("https");
        parts.Host.ShouldBe("example.com");
        parts.Port.ShouldBe(8443);
        parts.IsDefaultPort.ShouldBeFalse();
        parts.Path.ShouldBe("/a%20b/c");
        parts.Query.ShouldBe("?q=caf%C3%A9+au+lait&flag&empty=");
        parts.Fragment.ShouldBe("#top");
        parts.QueryParameters.ShouldBe(
            [new QueryParameter("q", "café au lait"), new QueryParameter("flag", ""), new QueryParameter("empty", "")]);
    }

    [Fact]
    public void Parse_reports_the_default_port()
    {
        var parts = UrlTools.Parse("http://localhost");

        parts.Port.ShouldBe(80);
        parts.IsDefaultPort.ShouldBeTrue();
        parts.Path.ShouldBe("/");
        parts.Query.ShouldBeEmpty();
        parts.QueryParameters.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("example.com/path")]
    [InlineData("")]
    [InlineData("/api/users")]
    [InlineData(@"C:\temp\report.txt")]
    [InlineData(@"\\server\share\report.txt")]
    public void Parse_rejects_relative_or_invalid_urls_and_local_paths(string url)
    {
        Should.Throw<FormatException>(() => UrlTools.Parse(url));
    }

    [Fact]
    public void Parse_accepts_an_explicit_file_url()
    {
        var parts = UrlTools.Parse("file:///etc/hosts");

        parts.Scheme.ShouldBe("file");
        parts.Path.ShouldBe("/etc/hosts");
    }

    [Theory]
    [InlineData("https://api.test/search", "https://api.test/search?q=a%20b&lang=en")]
    [InlineData("https://api.test/search?page=2", "https://api.test/search?page=2&q=a%20b&lang=en")]
    [InlineData("https://api.test/search?", "https://api.test/search?q=a%20b&lang=en")]
    [InlineData("https://api.test/search#results", "https://api.test/search?q=a%20b&lang=en#results")]
    [InlineData("https://api.test/s?x=1#frag", "https://api.test/s?x=1&q=a%20b&lang=en#frag")]
    public void Appends_query_parameters_before_the_fragment(string baseUrl, string expected)
    {
        UrlTools.AppendQuery(baseUrl, [new QueryParameter("q", "a b"), new QueryParameter("lang", "en")]).ShouldBe(expected);
    }

    [Fact]
    public void Append_with_no_parameters_returns_the_base_url()
    {
        UrlTools.AppendQuery("https://x.test/#a", []).ShouldBe("https://x.test/#a");
    }

    [Theory]
    [InlineData("q=search", "q", "search")]
    [InlineData("empty=", "empty", "")]
    [InlineData("expr=a=b", "expr", "a=b")]
    public void Parses_name_value_pairs(string pair, string name, string value)
    {
        UrlTools.ParsePair(pair).ShouldBe(new QueryParameter(name, value));
    }

    [Theory]
    [InlineData("novalue")]
    [InlineData("=value")]
    public void Rejects_malformed_pairs(string pair)
    {
        Should.Throw<ArgumentException>(() => UrlTools.ParsePair(pair)).Message.ShouldContain("name=value");
    }

    [Fact]
    public void Parses_a_bare_query_string()
    {
        UrlTools.ParseQuery("a=1&&b=two+words").ShouldBe([new QueryParameter("a", "1"), new QueryParameter("b", "two words")]);
    }
}
