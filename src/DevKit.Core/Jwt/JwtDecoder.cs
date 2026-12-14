using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using DevKit.Core.Codecs;
using DevKit.Core.Json;

namespace DevKit.Core.Jwt;

/// <summary>
/// Decodes JSON Web Tokens (RFC 7519) in the three-part JWS compact form, for reading only. The signature is never
/// verified, so a decoded token says nothing about whether it can be trusted.
/// </summary>
public static class JwtDecoder
{
    private const string BearerScheme = "Bearer";

    // A NumericDate is a number of seconds since 1970-01-01T00:00:00Z. About 31,700 years either way is far beyond
    // what DateTime can hold, and small enough that converting it to ticks cannot overflow a decimal.
    private const decimal MaxAbsoluteSeconds = 1_000_000_000_000m;

    /// <summary>Gets the registered claims whose value is a NumericDate, in the order they are reported.</summary>
    public static IReadOnlyList<string> TimeClaimNames { get; } = ["iat", "nbf", "exp"];

    /// <summary>
    /// Decodes <paramref name="token"/>. Surrounding whitespace and an optional <c>Bearer</c> prefix (as in an
    /// <c>Authorization</c> header) are ignored. The header and payload must be base64url-encoded UTF-8 JSON objects;
    /// the signature may be empty (an unsecured JWT) and is only checked for being base64url.
    /// </summary>
    /// <param name="token">The JWT text.</param>
    /// <param name="timeProvider">The clock that the <c>iat</c>, <c>nbf</c> and <c>exp</c> times are compared with.</param>
    /// <exception cref="FormatException">The text is not a well-formed signed JWT.</exception>
    public static DecodedJwt Decode(string token, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var parts = Normalize(token).Split('.');
        if (parts.Length == 5)
        {
            throw new FormatException(
                "The input is an encrypted JWT (JWE, five parts); only signed JWTs (three parts) can be decoded without the key.");
        }

        if (parts.Length != 3)
        {
            throw new FormatException(
                $"The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has {parts.Length}.");
        }

        var warnings = new List<string>();
        var header = DecodeJsonObject(parts[0], "header", warnings);
        var payload = DecodeJsonObject(parts[1], "payload", warnings);
        if (parts[2].Length > 0 && !Base64Codec.TryDecodeUrl(parts[2], out _))
        {
            throw new FormatException("The JWT signature is not valid base64url.");
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var times = new List<JwtTimeClaim>();
        foreach (var name in TimeClaimNames)
        {
            if (!payload.TryGetProperty(name, out var value))
            {
                continue;
            }

            if (TryReadNumericDate(value, out var utc))
            {
                times.Add(new JwtTimeClaim(name, utc, DescribeRelative(name, utc - now)));
            }
            else
            {
                warnings.Add($"the {name} claim is not a NumericDate (seconds since 1970-01-01T00:00:00Z), so its time is not shown");
            }
        }

        return new DecodedJwt(header, payload, parts[2], times, warnings);
    }

    /// <summary>Formats a positive duration in whole units, such as <c>1 second</c>, <c>90 minutes</c> or <c>8 years</c>.</summary>
    /// <remarks>
    /// Each unit is used until there are two of the next one, so the value is never truncated by more than a third.
    /// A year is 365 days.
    /// </remarks>
    internal static string FormatDuration(TimeSpan duration) => duration switch
    {
        { TotalSeconds: < 120 } => Quantity((long)duration.TotalSeconds, "second"),
        { TotalMinutes: < 120 } => Quantity((long)duration.TotalMinutes, "minute"),
        { TotalHours: < 48 } => Quantity((long)duration.TotalHours, "hour"),
        { TotalDays: < 730 } => Quantity((long)duration.TotalDays, "day"),
        _ => Quantity((long)(duration.TotalDays / 365), "year"),
    };

    private static string Normalize(string token)
    {
        var text = token.AsSpan().Trim();
        if (text.Equals(BearerScheme, StringComparison.OrdinalIgnoreCase)
            || (text.StartsWith(BearerScheme, StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(text[BearerScheme.Length])))
        {
            text = text[BearerScheme.Length..].TrimStart();
        }

        if (text.IsEmpty)
        {
            throw new FormatException("The token is empty.");
        }

        // A JWT never contains whitespace. Without this check, two tokens on separate lines would split into five
        // parts and be reported as an encrypted JWT, and a token wrapped across lines as bad base64url.
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                throw new FormatException("The token contains whitespace; a JWT has none, so pass a single token on one line.");
            }
        }

        return text.ToString();
    }

    private static JsonElement DecodeJsonObject(string part, string name, List<string> warnings)
    {
        if (part.Length == 0)
        {
            throw new FormatException($"The JWT {name} is empty.");
        }

        if (!Base64Codec.TryDecodeUrl(part, out var utf8))
        {
            throw new FormatException($"The JWT {name} is not valid base64url.");
        }

        // JsonElement.Parse does not check the bytes inside strings, so invalid UTF-8 would show up as U+FFFD.
        if (!Utf8.IsValid(utf8))
        {
            throw new FormatException($"The JWT {name} is not UTF-8 text.");
        }

        JsonElement element;
        try
        {
            element = JsonElement.Parse(utf8);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"The JWT {name} is {JsonValidationResult.FromException(ex).Describe()}", ex);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            var kind = element.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? "boolean"
                : element.ValueKind.ToString().ToLowerInvariant();
            throw new FormatException($"The JWT {name} is a JSON {kind}, not an object.");
        }

        // RFC 7519 requires unique names, and readers disagree about duplicates (this one, like ECMAScript, keeps the
        // last), which makes them a way to slip a different claim past one of two systems.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name) && reported.Add(property.Name))
            {
                // Escaped as in JSON, so a name with control characters cannot drive the terminal.
                var escaped = JsonEncodedText.Encode(property.Name, JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
                warnings.Add($"the {name} has \"{escaped}\" more than once; the last value counts");
            }
        }

        return element;
    }

    private static bool TryReadNumericDate(JsonElement value, out DateTime utc)
    {
        utc = default;
        if (value.ValueKind != JsonValueKind.Number
            || !value.TryGetDecimal(out var seconds)
            || Math.Abs(seconds) > MaxAbsoluteSeconds)
        {
            return false;
        }

        var ticks = DateTime.UnixEpoch.Ticks + decimal.Truncate(seconds * TimeSpan.TicksPerSecond);
        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        utc = new DateTime((long)ticks, DateTimeKind.Utc);
        return true;
    }

    // A time equal to now counts as past: RFC 7519 rejects a token at its exp time and accepts it from its nbf time.
    private static string DescribeRelative(string claim, TimeSpan fromNow)
    {
        var isPast = fromNow <= TimeSpan.Zero;
        var duration = fromNow.Duration();
        var amount = duration < TimeSpan.FromSeconds(1) ? null : FormatDuration(duration);
        var ago = amount is null ? "just now" : $"{amount} ago";
        var later = amount is null ? "in less than a second" : $"in {amount}";

        return claim switch
        {
            "exp" => isPast ? $"expired {ago}" : $"expires {later}",
            "nbf" => isPast ? $"became valid {ago}" : $"not valid yet; becomes valid {later}",
            _ => isPast ? $"issued {ago}" : $"issued in the future ({later})",
        };
    }

    private static string Quantity(long count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
}

/// <summary>A decoded JWT. Its signature has not been verified, so none of its claims can be trusted.</summary>
/// <param name="Header">The JOSE header, a JSON object.</param>
/// <param name="Payload">The claims set, a JSON object.</param>
/// <param name="Signature">The signature part as it appears in the token (base64url); empty for an unsecured JWT.</param>
/// <param name="TimeClaims">The <c>iat</c>, <c>nbf</c> and <c>exp</c> claims that hold a valid NumericDate, in that order.</param>
/// <param name="Warnings">Problems that do not stop decoding, such as a duplicate claim or a time that is not a number.</param>
public sealed record DecodedJwt(
    JsonElement Header,
    JsonElement Payload,
    string Signature,
    IReadOnlyList<JwtTimeClaim> TimeClaims,
    IReadOnlyList<string> Warnings);

/// <summary>A registered time claim, converted to UTC and described relative to the current time.</summary>
/// <param name="Name">The claim name: <c>iat</c>, <c>nbf</c> or <c>exp</c>.</param>
/// <param name="Utc">The time the claim holds.</param>
/// <param name="Relative">The time relative to now, such as <c>expired 5 minutes ago</c> or <c>expires in 2 hours</c>.</param>
public sealed record JwtTimeClaim(string Name, DateTime Utc, string Relative)
{
    /// <summary>Gets <see cref="Utc"/> in ISO 8601 form, such as <c>2018-01-18T01:30:22Z</c>; fractions of a second only when there are any.</summary>
    public string Iso8601 => Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
}
