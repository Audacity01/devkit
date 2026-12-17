namespace DevKit.Core.Config;

/// <summary>The names of the rules <see cref="ConfigChecker"/> reports, as every output format writes them.</summary>
public static class ConfigRules
{
    /// <summary>The text is not valid JSON, or not valid JSONC where JSONC is allowed.</summary>
    public const string InvalidJson = "invalid-json";

    /// <summary>The bytes are not valid UTF-8, or not valid UTF-16 or UTF-32 after a byte-order mark.</summary>
    public const string InvalidEncoding = "invalid-encoding";

    /// <summary>The top level of an <c>appsettings*.json</c> file is not an object, which .NET requires.</summary>
    public const string NotAnObject = "not-an-object";

    /// <summary>
    /// A key is set twice: in an <c>appsettings*.json</c> file, a configuration key in any spelling, as .NET compares
    /// them; in any other file, a property name repeated in one object.
    /// </summary>
    public const string DuplicateKey = "duplicate-key";

    /// <summary>A property name or string in an <c>appsettings*.json</c> file has an unpaired surrogate escape such as <c>\uD800</c>.</summary>
    public const string InvalidString = "invalid-string";

    /// <summary>An <c>appsettings.{Environment}.json</c> file sets a key that <c>appsettings.json</c> beside it does not have.</summary>
    public const string EnvKeyNotInBase = "env-key-not-in-base";
}

/// <summary>
/// One problem in a checked file. It names keys and positions but never holds a value from the file; a syntax error's
/// message may quote the one character, or the few letters of a misspelt <c>true</c>, <c>false</c> or <c>null</c>, where
/// parsing stopped (.NET's own message for a misspelt literal goes on to the end of the input; that part is left out).
/// </summary>
/// <param name="Rule">The rule, one of <see cref="ConfigRules"/>.</param>
/// <param name="Message">What is wrong, in one sentence or two.</param>
/// <param name="Line">The 1-based line, when known.</param>
/// <param name="Column">The 1-based column in characters (UTF-16 code units), when known.</param>
/// <param name="Key">
/// The key the problem is about, when there is one: a configuration key such as <c>Logging:LogLevel:Default</c> in an
/// <c>appsettings*.json</c> file, or a JSONPath such as <c>$.compilerOptions.paths</c> in another file.
/// </param>
public sealed record ConfigProblem(string Rule, string Message, long? Line, long? Column, string? Key = null);
