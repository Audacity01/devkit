using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace DevKit.Cli.Tests;

public sealed class JwtCommandTests
{
    private const string Header = """{"alg":"HS256","typ":"JWT"}""";

    // 2027-01-15T08:00:00Z; the payload below was issued an hour earlier and expires five minutes later.
    private const long NowSeconds = 1_800_000_000;
    private const string Payload = """{"sub":"42","name":"Zoë","iat":1799996400,"nbf":1799996400,"exp":1800000300}""";

    private static readonly FixedTimeProvider s_clock = new(DateTimeOffset.FromUnixTimeSeconds(NowSeconds));

    private static readonly string s_token = Token(Payload);

    private static string Token(string payload, string header = Header, string signature = "c2lnbmF0dXJl") =>
        $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header))}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload))}.{signature}";

    private static Task<CliResult> RunAsync(string? stdin, params string[] args) =>
        CliHarness.RunAsync(args, stdin is null ? null : Encoding.UTF8.GetBytes(stdin), timeProvider: s_clock);

    [Fact]
    public async Task Decode_prints_the_header_payload_times_and_signature()
    {
        var result = await RunAsync(null, "jwt", "decode", s_token);

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe("""
            Header:
            {
              "alg": "HS256",
              "typ": "JWT"
            }

            Payload:
            {
              "sub": "42",
              "name": "Zoë",
              "iat": 1799996400,
              "nbf": 1799996400,
              "exp": 1800000300
            }

            Times (UTC):
              iat  2027-01-15T07:00:00Z  issued 60 minutes ago
              nbf  2027-01-15T07:00:00Z  became valid 60 minutes ago
              exp  2027-01-15T08:05:00Z  expires in 5 minutes

            Signature (not verified): c2lnbmF0dXJl

            """.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("<t>\n")]
    [InlineData("<t>\r\n")]
    [InlineData("Bearer <t>\n")]
    [InlineData("  bearer\t<t>  \n\n")]
    public async Task Decode_reads_standard_input_and_ignores_whitespace_and_a_bearer_prefix(string stdin)
    {
        var result = await RunAsync(stdin.Replace("<t>", s_token, StringComparison.Ordinal), "jwt", "decode");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain("  exp  2027-01-15T08:05:00Z  expires in 5 minutes\n");
    }

    [Fact]
    public async Task Decode_reads_standard_input_for_a_dash()
    {
        var result = await RunAsync(s_token, "jwt", "decode", "-");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldStartWith("Header:\n");
    }

    [Fact]
    public async Task Decode_accepts_a_bearer_prefix_in_the_argument()
    {
        var result = await RunAsync(null, "jwt", "decode", $"Bearer {s_token}");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain("\"sub\": \"42\"");
    }

    [Fact]
    public async Task Decode_can_print_one_json_object()
    {
        var result = await RunAsync(null, "jwt", "decode", s_token, "--json");

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBeEmpty();
        result.Stdout.ShouldBe("""
            {
              "header": {
                "alg": "HS256",
                "typ": "JWT"
              },
              "payload": {
                "sub": "42",
                "name": "Zoë",
                "iat": 1799996400,
                "nbf": 1799996400,
                "exp": 1800000300
              },
              "signature": "c2lnbmF0dXJl",
              "signatureVerified": false,
              "times": {
                "iat": {
                  "utc": "2027-01-15T07:00:00Z",
                  "relative": "issued 60 minutes ago"
                },
                "nbf": {
                  "utc": "2027-01-15T07:00:00Z",
                  "relative": "became valid 60 minutes ago"
                },
                "exp": {
                  "utc": "2027-01-15T08:05:00Z",
                  "relative": "expires in 5 minutes"
                }
              }
            }

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Decode_json_has_empty_times_and_signature_for_an_unsecured_token_without_times()
    {
        var result = await RunAsync(null, "jwt", "decode", "--json", Token("""{"sub":"<b>"}""", header: """{"alg":"none"}""", signature: ""));

        result.ExitCode.ShouldBe(0);
        using var json = JsonDocument.Parse(result.Stdout);
        json.RootElement.GetProperty("payload").GetProperty("sub").GetString().ShouldBe("<b>");
        json.RootElement.GetProperty("signature").GetString().ShouldBeEmpty();
        json.RootElement.GetProperty("signatureVerified").GetBoolean().ShouldBeFalse();
        json.RootElement.GetProperty("times").EnumerateObject().ShouldBeEmpty();
        result.Stdout.ShouldContain("\"sub\": \"<b>\"");
    }

    [Fact]
    public async Task Decode_says_none_for_an_empty_signature_and_omits_times_when_there_are_none()
    {
        var result = await RunAsync(null, "jwt", "decode", Token("""{"sub":"x"}""", header: """{"alg":"none"}""", signature: ""));

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldNotContain("Times");
        result.Stdout.ShouldEndWith("}\n\nSignature (not verified): none\n");
    }

    [Fact]
    public async Task Decode_aligns_times_with_fractional_seconds()
    {
        var result = await RunAsync(null, "jwt", "decode", Token("""{"iat":1799999999.5,"exp":1800000300}"""));

        result.Stdout.ShouldContain(
            "Times (UTC):\n" +
            "  iat  2027-01-15T07:59:59.5Z  issued just now\n" +
            "  exp  2027-01-15T08:05:00Z    expires in 5 minutes\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decode_warns_on_standard_error_and_still_succeeds(bool json)
    {
        string[] args = json ? ["jwt", "decode", "--json"] : ["jwt", "decode"];
        var token = Token("""{"exp":"tomorrow","sub":"a","sub":"b"}""");

        var result = await RunAsync(token, args);

        result.ExitCode.ShouldBe(0);
        result.Stderr.ShouldBe(
            "warning: the payload has \"sub\" more than once; the last value counts\n" +
            "warning: the exp claim is not a NumericDate (seconds since 1970-01-01T00:00:00Z), so its time is not shown\n");
        if (json)
        {
            using var document = JsonDocument.Parse(result.Stdout);
            document.RootElement.GetProperty("times").EnumerateObject().ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData("", "error: The token is empty.\n")]
    [InlineData("Bearer ", "error: The token is empty.\n")]
    [InlineData("not-a-token", "error: The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 1.\n")]
    [InlineData("a.b.c.d.e", "error: The input is an encrypted JWT (JWE, five parts); only signed JWTs (three parts) can be decoded without the key.\n")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.e+J9.sig", "error: The JWT payload is not valid base64url.\n")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.W10.sig", "error: The JWT payload is a JSON array, not an object.\n")]
    public async Task Decode_rejects_malformed_tokens_with_exit_code_1(string token, string error)
    {
        var result = await RunAsync(null, "jwt", "decode", token);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(error);
    }

    [Fact]
    public async Task Decode_rejects_two_tokens_on_standard_input()
    {
        var result = await RunAsync($"{s_token}\n{s_token}\n", "jwt", "decode");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: The token contains whitespace; a JWT has none, so pass a single token on one line.\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decode_escapes_control_characters_in_the_header_and_payload(bool json)
    {
        var token = Token("{\"sub\":\"\\u001b[2J\\u009b31m\"}", header: "{\"alg\":\"HS256\",\"kid\":\"\\u0007\"}");

        string[] args = json ? ["jwt", "decode", token, "--json"] : ["jwt", "decode", token];

        var result = await RunAsync(null, args);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain("\"sub\": \"\\u001B[2J\\u009B31m\"");
        result.Stdout.ShouldContain("\"kid\": \"\\u0007\"");
        result.Stdout.ShouldNotContain('\u001b');
        result.Stdout.ShouldNotContain('\u009b');
        result.Stdout.ShouldNotContain('\u0007');
    }

    [Fact]
    public async Task Decode_rejects_invalid_json_with_exit_code_1()
    {
        var result = await RunAsync(null, "jwt", "decode", Token("""{"sub":}"""), "--json");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldStartWith("error: The JWT payload is invalid JSON at line 1, position 8: ");
    }

    [Fact]
    public async Task Decode_rejects_standard_input_that_is_not_utf8()
    {
        var result = await CliHarness.RunAsync(["jwt", "decode"], [0x65, 0x79, 0xFF], timeProvider: s_clock);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldStartWith("error: the input is not UTF-8 text");
    }

    [Fact]
    public async Task Decode_without_a_token_at_a_terminal_is_a_usage_error()
    {
        var result = await RunAsync(null, "jwt", "decode");

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: no input: pass the value as an argument, or pipe it to standard input ('-' reads it explicitly)\n");
    }

    [Fact]
    public async Task Decode_compares_times_with_the_system_clock_by_default()
    {
        var result = await CliHarness.RunAsync("jwt", "decode", Token("""{"exp":4102444800}"""));

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldContain("  exp  2100-01-01T00:00:00Z  expires in ");
    }

    [Fact]
    public async Task Help_says_that_the_signature_is_not_verified()
    {
        var group = await CliHarness.RunAsync("jwt", "--help");
        var decode = await CliHarness.RunAsync("jwt", "decode", "--help");

        group.Stdout.ShouldContain("signatures are NOT verified");
        decode.Stdout.ShouldContain("the signature is NOT verified");
    }
}
