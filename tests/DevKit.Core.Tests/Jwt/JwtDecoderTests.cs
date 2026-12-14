using System.Buffers.Text;
using System.Globalization;
using System.Text;
using DevKit.Core.Jwt;

namespace DevKit.Core.Tests.Jwt;

public sealed class JwtDecoderTests
{
    /// <summary>The example token from jwt.io.</summary>
    private const string JwtIoExample =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4gRG9lIiwiaWF0IjoxNTE2MjM5MDIyfQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";

    private const string Header = """{"alg":"HS256","typ":"JWT"}""";

    // 2027-01-15T08:00:00Z.
    private const long NowSeconds = 1_800_000_000;

    private static readonly FixedTimeProvider s_clock = new(DateTimeOffset.FromUnixTimeSeconds(NowSeconds));

    private static string Part(string json) => Part(Encoding.UTF8.GetBytes(json));

    private static string Part(byte[] bytes) => Base64Url.EncodeToString(bytes);

    private static string Token(string payload, string header = Header, string signature = "c2lnbmF0dXJl") =>
        $"{Part(header)}.{Part(payload)}.{signature}";

    private static DecodedJwt Decode(string token) => JwtDecoder.Decode(token, s_clock);

    private static string At(decimal secondsFromNow) => (NowSeconds + secondsFromNow).ToString(CultureInfo.InvariantCulture);

    [Fact]
    public void Decodes_the_jwt_io_example()
    {
        var jwt = Decode(JwtIoExample);

        jwt.Header.GetProperty("alg").GetString().ShouldBe("HS256");
        jwt.Header.GetProperty("typ").GetString().ShouldBe("JWT");
        jwt.Payload.GetRawText().ShouldBe("""{"sub":"1234567890","name":"John Doe","iat":1516239022}""");
        jwt.Signature.ShouldBe("SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c");
        jwt.TimeClaims.ShouldHaveSingleItem().ShouldBe(
            new JwtTimeClaim("iat", new DateTime(2018, 1, 18, 1, 30, 22, DateTimeKind.Utc), "issued 8 years ago"));
        jwt.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Decodes_the_rfc7519_example_with_line_breaks_inside_the_json()
    {
        var jwt = Decode(
            "eyJ0eXAiOiJKV1QiLA0KICJhbGciOiJIUzI1NiJ9" +
            ".eyJpc3MiOiJqb2UiLA0KICJleHAiOjEzMDA4MTkzODAsDQogImh0dHA6Ly9leGFtcGxlLmNvbS9pc19yb290Ijp0cnVlfQ" +
            ".dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk");

        jwt.Header.GetRawText().ShouldBe("{\"typ\":\"JWT\",\r\n \"alg\":\"HS256\"}");
        jwt.Payload.GetProperty("iss").GetString().ShouldBe("joe");
        jwt.Payload.GetProperty("http://example.com/is_root").GetBoolean().ShouldBeTrue();
        var exp = jwt.TimeClaims.ShouldHaveSingleItem();
        exp.Name.ShouldBe("exp");
        exp.Iso8601.ShouldBe("2011-03-22T18:43:00Z");
        exp.Relative.ShouldBe("expired 15 years ago");
    }

    [Theory]
    [InlineData("<t>")]
    [InlineData("  <t>  ")]
    [InlineData("<t>\n")]
    [InlineData("\r\n<t>\r\n")]
    [InlineData("Bearer <t>")]
    [InlineData("bearer <t>")]
    [InlineData("BEARER\t<t>")]
    [InlineData("  Bearer    <t>\r\n")]
    public void Ignores_surrounding_whitespace_and_a_bearer_prefix(string input)
    {
        var jwt = Decode(input.Replace("<t>", JwtIoExample, StringComparison.Ordinal));

        jwt.Signature.ShouldBe("SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c");
    }

    [Fact]
    public void Accepts_an_unsecured_jwt_with_an_empty_signature()
    {
        var jwt = Decode(Token("""{"sub":"x"}""", header: """{"alg":"none"}""", signature: string.Empty));

        jwt.Header.GetProperty("alg").GetString().ShouldBe("none");
        jwt.Signature.ShouldBeEmpty();
    }

    [Fact]
    public void Accepts_padded_parts()
    {
        var jwt = Decode("eyJhIjoxfQ==.eyJiIjoyfQ==.c2ln");

        jwt.Header.GetRawText().ShouldBe("""{"a":1}""");
        jwt.Payload.GetRawText().ShouldBe("""{"b":2}""");
    }

    [Fact]
    public void Keeps_non_ascii_text()
    {
        var jwt = Decode(Token("""{"name":"Zoë ☕"}"""));

        jwt.Payload.GetProperty("name").GetString().ShouldBe("Zoë ☕");
    }

    [Theory]
    [InlineData("", "The token is empty.")]
    [InlineData(" \r\n\t", "The token is empty.")]
    [InlineData("Bearer", "The token is empty.")]
    [InlineData("bearer   \n", "The token is empty.")]
    [InlineData("abc", "The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 1.")]
    [InlineData("<h>.<p>", "The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 2.")]
    [InlineData("<h>.<p>.sig.x", "The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 4.")]
    [InlineData("<h>.<p>.sig.", "The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 4.")]
    [InlineData("Bearer: <h>.<p>.sig", "The token contains whitespace; a JWT has none, so pass a single token on one line.")]
    [InlineData("<h>.<p>.sig\n<h>.<p>.sig", "The token contains whitespace; a JWT has none, so pass a single token on one line.")]
    [InlineData("<h>.<p>\r\n.sig", "The token contains whitespace; a JWT has none, so pass a single token on one line.")]
    [InlineData("Bearer\u00A0<h>.<p>.sig x", "The token contains whitespace; a JWT has none, so pass a single token on one line.")]
    [InlineData("Bearer:<h>.<p>.sig", "The JWT header is not valid base64url.")]
    [InlineData("<h>.a.b.c.d", "The input is an encrypted JWT (JWE, five parts); only signed JWTs (three parts) can be decoded without the key.")]
    [InlineData(".<p>.sig", "The JWT header is empty.")]
    [InlineData("<h>..sig", "The JWT payload is empty.")]
    [InlineData("e+J.<p>.sig", "The JWT header is not valid base64url.")]
    [InlineData("<h>.eyJiIjoyfQ=.sig", "The JWT payload is not valid base64url.")]
    [InlineData("<h>.Zh.sig", "The JWT payload is not valid base64url.")]
    [InlineData("<h>.<p>.SflK/xwRJ", "The JWT signature is not valid base64url.")]
    [InlineData("<h>.<p>.S", "The JWT signature is not valid base64url.")]
    public void Rejects_malformed_tokens(string token, string message)
    {
        token = token.Replace("<h>", Part(Header), StringComparison.Ordinal).Replace("<p>", Part("{}"), StringComparison.Ordinal);

        Should.Throw<FormatException>(() => Decode(token)).Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("[1,2]", "array")]
    [InlineData("\"text\"", "string")]
    [InlineData("42", "number")]
    [InlineData("true", "boolean")]
    [InlineData("null", "null")]
    public void Rejects_a_payload_or_header_that_is_not_an_object(string json, string kind)
    {
        Should.Throw<FormatException>(() => Decode(Token(json))).Message
            .ShouldBe($"The JWT payload is a JSON {kind}, not an object.");
        Should.Throw<FormatException>(() => Decode(Token("{}", header: json))).Message
            .ShouldBe($"The JWT header is a JSON {kind}, not an object.");
    }

    [Fact]
    public void Rejects_invalid_json_with_its_position()
    {
        var ex = Should.Throw<FormatException>(() => Decode(Token("""{"sub":"x",}""")));

        ex.Message.ShouldStartWith("The JWT payload is invalid JSON at line 1, position 12: ");
        ex.InnerException.ShouldBeAssignableTo<System.Text.Json.JsonException>();
    }

    [Fact]
    public void Rejects_a_payload_that_is_not_utf8()
    {
        var token = $"{Part(Header)}.{Part([.. "{\"name\":\""u8, 0xFF, .. "\"}"u8])}.c2ln";

        Should.Throw<FormatException>(() => Decode(token)).Message.ShouldBe("The JWT payload is not UTF-8 text.");
    }

    [Theory]
    [InlineData("exp", -300, "expired 5 minutes ago")]
    [InlineData("exp", -1, "expired 1 second ago")]
    [InlineData("exp", 0, "expired just now")]
    [InlineData("exp", 0.5, "expires in less than a second")]
    [InlineData("exp", 7200, "expires in 2 hours")]
    [InlineData("nbf", -259200, "became valid 3 days ago")]
    [InlineData("nbf", 0, "became valid just now")]
    [InlineData("nbf", 90, "not valid yet; becomes valid in 90 seconds")]
    [InlineData("iat", -252461000, "issued 8 years ago")]
    [InlineData("iat", -0.25, "issued just now")]
    [InlineData("iat", 600, "issued in the future (in 10 minutes)")]
    public void Describes_time_claims_relative_to_now(string claim, double secondsFromNow, string relative)
    {
        var jwt = Decode(Token($$"""{"{{claim}}":{{At((decimal)secondsFromNow)}}}"""));

        var time = jwt.TimeClaims.ShouldHaveSingleItem();
        time.Name.ShouldBe(claim);
        time.Utc.ShouldBe(DateTime.UnixEpoch.AddSeconds(NowSeconds + secondsFromNow));
        time.Utc.Kind.ShouldBe(DateTimeKind.Utc);
        time.Relative.ShouldBe(relative);
        jwt.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Reports_time_claims_in_the_order_iat_nbf_exp()
    {
        var jwt = Decode(Token($$"""{"exp":{{At(3600)}},"sub":"x","nbf":{{At(-60)}},"iat":{{At(-60)}}}"""));

        jwt.TimeClaims.Select(claim => claim.Name).ShouldBe(["iat", "nbf", "exp"]);
        jwt.TimeClaims.Select(claim => claim.Relative).ShouldBe(["issued 60 seconds ago", "became valid 60 seconds ago", "expires in 60 minutes"]);
    }

    [Theory]
    [InlineData("1516239022", "2018-01-18T01:30:22Z")]
    [InlineData("1516239022.5", "2018-01-18T01:30:22.5Z")]
    [InlineData("1516239022.123", "2018-01-18T01:30:22.123Z")]
    [InlineData("1.516239022E9", "2018-01-18T01:30:22Z")]
    [InlineData("0", "1970-01-01T00:00:00Z")]
    [InlineData("-1.5", "1969-12-31T23:59:58.5Z")]
    [InlineData("253402300799.9999999", "9999-12-31T23:59:59.9999999Z")]
    [InlineData("-62135596800", "0001-01-01T00:00:00Z")]
    public void Converts_numeric_dates_to_iso_8601_utc(string value, string iso8601)
    {
        var jwt = Decode(Token($$"""{"iat":{{value}}}"""));

        jwt.TimeClaims.ShouldHaveSingleItem().Iso8601.ShouldBe(iso8601);
    }

    [Theory]
    [InlineData("\"1516239022\"")]
    [InlineData("\"tomorrow\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[1516239022]")]
    [InlineData("1e400")]
    [InlineData("1e13")]
    [InlineData("253402300800")]
    [InlineData("-62135596801")]
    public void Warns_about_time_claims_that_are_not_numeric_dates(string value)
    {
        var jwt = Decode(Token($$"""{"exp":{{value}},"iat":{{At(-5)}}}"""));

        jwt.TimeClaims.ShouldHaveSingleItem().Name.ShouldBe("iat");
        jwt.Warnings.ShouldBe(["the exp claim is not a NumericDate (seconds since 1970-01-01T00:00:00Z), so its time is not shown"]);
    }

    [Fact]
    public void Warns_about_duplicate_names_once_each_and_uses_the_last_value()
    {
        var jwt = Decode(Token(
            $$"""{"exp":{{At(-60)}},"sub":"a","exp":{{At(-30)}},"sub":"b","exp":{{At(600)}}}""",
            header: """{"alg":"HS256","alg":"none"}"""));

        jwt.Warnings.ShouldBe([
            "the header has \"alg\" more than once; the last value counts",
            "the payload has \"exp\" more than once; the last value counts",
            "the payload has \"sub\" more than once; the last value counts",
        ]);
        jwt.TimeClaims.ShouldHaveSingleItem().Relative.ShouldBe("expires in 10 minutes");
    }

    [Fact]
    public void Escapes_control_characters_and_quotes_in_duplicate_names()
    {
        var jwt = Decode(Token("{\"x\\u001b[2J\\\"\":1,\"x\\u001b[2J\\\"\":2}"));

        jwt.Warnings.ShouldBe(["the payload has \"x\\u001B[2J\\\"\" more than once; the last value counts"]);
    }

    [Fact]
    public void Has_no_time_claims_when_the_payload_has_none()
    {
        var jwt = Decode(Token("""{"sub":"x","expires":1}"""));

        jwt.TimeClaims.ShouldBeEmpty();
        jwt.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Uses_the_time_provider_for_now()
    {
        var token = Token("""{"exp":1000}""");

        JwtDecoder.Decode(token, new FixedTimeProvider(DateTimeOffset.FromUnixTimeSeconds(400))).TimeClaims[0].Relative
            .ShouldBe("expires in 10 minutes");
        JwtDecoder.Decode(token, new FixedTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000))).TimeClaims[0].Relative
            .ShouldBe("expired just now");
    }

    [Theory]
    [InlineData(1, "1 second")]
    [InlineData(59, "59 seconds")]
    [InlineData(119.9, "119 seconds")]
    [InlineData(120, "2 minutes")]
    [InlineData(7199, "119 minutes")]
    [InlineData(7200, "2 hours")]
    [InlineData(172_799, "47 hours")]
    [InlineData(172_800, "2 days")]
    [InlineData(63_071_999, "729 days")]
    [InlineData(63_072_000, "2 years")]
    [InlineData(315_360_000, "10 years")]
    public void Formats_durations_in_whole_units(double seconds, string expected)
    {
        JwtDecoder.FormatDuration(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
    }

    [Fact]
    public void Rejects_null_arguments()
    {
        Should.Throw<ArgumentNullException>(() => JwtDecoder.Decode(null!, s_clock));
        Should.Throw<ArgumentNullException>(() => JwtDecoder.Decode(JwtIoExample, null!));
    }

    [Fact]
    public void Lists_the_registered_time_claims()
    {
        JwtDecoder.TimeClaimNames.ShouldBe(["iat", "nbf", "exp"]);
    }
}
