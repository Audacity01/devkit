using System.Text.Json;

namespace DevKit.Core.Json;

/// <summary>The JSON dialect a document is read in.</summary>
public enum JsonSyntax
{
    /// <summary>JSON as RFC 8259 defines it, in UTF-8: no comments and no trailing commas.</summary>
    Strict,

    /// <summary>
    /// JSON with comments, read the way .NET reads <c>appsettings.json</c> (see <see cref="Jsonc"/>): <c>//</c> and
    /// <c>/* */</c> comments and trailing commas are allowed, and text in UTF-16 or UTF-32 with a byte-order mark is
    /// read as well as UTF-8.
    /// </summary>
    Jsonc,
}

/// <summary>
/// JSON with comments (JSONC) as .NET reads it. <c>Microsoft.Extensions.Configuration.Json</c>, which loads
/// <c>appsettings.json</c>, and the .NET SDK, which reads <c>launchSettings.json</c> for <c>dotnet run</c>, both read
/// the file as text (a byte-order mark selects UTF-16 or UTF-32) and parse it with <see cref="JsonDocument"/>,
/// skipping comments and allowing trailing commas. <see cref="DocumentOptions"/> are those options.
/// </summary>
public static class Jsonc
{
    /// <summary>
    /// Gets the parser options .NET uses for configuration files: comments are skipped and trailing commas allowed;
    /// the maximum depth stays at the default, 64.
    /// </summary>
    public static JsonDocumentOptions DocumentOptions => new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Gets the reader options that match <see cref="DocumentOptions"/>.</summary>
    internal static JsonReaderOptions ReaderOptions => new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Gets whether .NET reads a file with this name as JSONC: <c>appsettings.json</c> and any other name that starts
    /// with <c>appsettings</c> and ends with <c>.json</c> (such as <c>appsettings.Development.json</c>),
    /// <c>launchSettings.json</c>, and any <c>*.jsonc</c> file. Only the file name counts, and case is ignored.
    /// </summary>
    public static bool IsJsoncFileName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = Path.GetFileName(path.AsSpan());
        return IsAppSettingsFileName(path)
            || name.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase)
            || name.Equals("launchSettings.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets whether a file is named like the configuration files an ASP.NET Core or worker app loads:
    /// <c>appsettings.json</c>, <c>appsettings.{Environment}.json</c> or any other name that starts with
    /// <c>appsettings</c> and ends with <c>.json</c>. Only the file name counts, and case is ignored. Such files are
    /// worth checking as .NET loads configuration (see <see cref="JsonConfigurationFile"/>), not only as JSONC.
    /// </summary>
    public static bool IsAppSettingsFileName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = Path.GetFileName(path.AsSpan());
        return name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The input is not valid JSON but is valid JSONC: it has comments or trailing commas, which
/// <see cref="JsonSyntax.Jsonc"/> accepts. The message and position are those of the JSON error.
/// </summary>
public sealed class JsoncOnlyException : JsonException
{
    /// <summary>Creates an exception without a message.</summary>
    public JsoncOnlyException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public JsoncOnlyException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    public JsoncOnlyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an exception from the error that strict JSON parsing reported.</summary>
    public JsoncOnlyException(JsonException jsonError)
        : base(jsonError?.Message, jsonError?.Path, jsonError?.LineNumber, jsonError?.BytePositionInLine, jsonError)
    {
    }
}
