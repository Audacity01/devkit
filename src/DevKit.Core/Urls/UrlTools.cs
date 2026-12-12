namespace DevKit.Core.Urls;

/// <summary>Percent-encodes, decodes, parses and builds URLs.</summary>
public static class UrlTools
{
    /// <summary>Percent-encodes every character outside the RFC 3986 unreserved set (UTF-8 based).</summary>
    public static string Encode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Uri.EscapeDataString(value);
    }

    /// <summary>Decodes percent-escapes. Invalid escapes are left as they are; <c>+</c> is not treated as a space.</summary>
    public static string Decode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Uri.UnescapeDataString(value);
    }

    /// <summary>Splits an absolute URL into its parts and decodes its query parameters.</summary>
    /// <exception cref="FormatException">The text is not an absolute URL with a scheme, such as a local path.</exception>
    public static UrlParts Parse(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        // Uri also accepts local paths as implicit file URLs: "/api/users" on Linux and macOS, "C:\temp" and UNC
        // paths everywhere. Only an explicit scheme counts, so the result is the same on every operating system.
        var text = url.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.IsFile && !text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)))
        {
            throw new FormatException($"'{url}' is not an absolute URL.");
        }

        return new UrlParts(
            uri.Scheme,
            uri.Host,
            uri.Port,
            uri.IsDefaultPort,
            uri.AbsolutePath,
            uri.Query,
            uri.Fragment,
            ParseQuery(uri.Query));
    }

    /// <summary>
    /// Decodes a query string (with or without the leading <c>?</c>) as <c>application/x-www-form-urlencoded</c>:
    /// pairs split on <c>&amp;</c>, and <c>+</c> means a space.
    /// </summary>
    public static IReadOnlyList<QueryParameter> ParseQuery(string query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var parameters = new List<QueryParameter>();
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            var name = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            parameters.Add(new QueryParameter(DecodeFormComponent(name), DecodeFormComponent(value)));
        }

        return parameters;
    }

    /// <summary>
    /// Appends percent-encoded query parameters to <paramref name="baseUrl"/>, keeping any existing query and
    /// placing the new parameters before the fragment.
    /// </summary>
    public static string AppendQuery(string baseUrl, IEnumerable<QueryParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentNullException.ThrowIfNull(parameters);

        var encoded = string.Join('&', parameters.Select(p => $"{Encode(p.Name)}={Encode(p.Value)}"));
        if (encoded.Length == 0)
        {
            return baseUrl;
        }

        var hash = baseUrl.IndexOf('#', StringComparison.Ordinal);
        var beforeFragment = hash < 0 ? baseUrl : baseUrl[..hash];
        var fragment = hash < 0 ? string.Empty : baseUrl[hash..];
        var separator = beforeFragment.Contains('?', StringComparison.Ordinal)
            ? (beforeFragment.EndsWith('?') || beforeFragment.EndsWith('&') ? string.Empty : "&")
            : "?";
        return beforeFragment + separator + encoded + fragment;
    }

    /// <summary>Parses a <c>name=value</c> argument. The value may be empty and may itself contain <c>=</c>.</summary>
    /// <exception cref="ArgumentException">There is no <c>=</c>, or the name is empty.</exception>
    public static QueryParameter ParsePair(string pair)
    {
        ArgumentNullException.ThrowIfNull(pair);

        var separator = pair.IndexOf('=', StringComparison.Ordinal);
        if (separator <= 0)
        {
            throw new ArgumentException($"Expected name=value but got '{pair}'.", nameof(pair));
        }

        return new QueryParameter(pair[..separator], pair[(separator + 1)..]);
    }

    private static string DecodeFormComponent(string component) =>
        Uri.UnescapeDataString(component.Replace('+', ' '));
}

/// <summary>The parts of an absolute URL.</summary>
/// <param name="Scheme">The scheme, such as <c>https</c>.</param>
/// <param name="Host">The host name or address.</param>
/// <param name="Port">The port, or the scheme's default port.</param>
/// <param name="IsDefaultPort">Whether <paramref name="Port"/> is the scheme's default.</param>
/// <param name="Path">The escaped absolute path.</param>
/// <param name="Query">The escaped query including the leading <c>?</c>, or empty.</param>
/// <param name="Fragment">The escaped fragment including the leading <c>#</c>, or empty.</param>
/// <param name="QueryParameters">The decoded query parameters, in order.</param>
public sealed record UrlParts(
    string Scheme,
    string Host,
    int Port,
    bool IsDefaultPort,
    string Path,
    string Query,
    string Fragment,
    IReadOnlyList<QueryParameter> QueryParameters);

/// <summary>A decoded query parameter.</summary>
/// <param name="Name">The parameter name.</param>
/// <param name="Value">The parameter value; empty when the URL has no <c>=</c> for it.</param>
public sealed record QueryParameter(string Name, string Value);
