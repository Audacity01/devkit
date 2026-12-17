using System.Text;
using System.Text.Json;
using DevKit.Core.Json;

namespace DevKit.Core.Config;

/// <summary>What <see cref="ConfigChecker.Check"/> found in one file.</summary>
public sealed class ConfigFileResult
{
    internal ConfigFileResult(IReadOnlyList<ConfigProblem> problems, ConfigKeys? keys = null)
    {
        Problems = problems;
        Keys = keys;
    }

    /// <summary>Gets the problems, in document order; empty when there are none.</summary>
    public IReadOnlyList<ConfigProblem> Problems { get; }

    /// <summary>
    /// Gets a value indicating whether the file was read as .NET configuration and its top level is an object, so that
    /// <see cref="ConfigChecker.CompareWithBase"/> can compare its keys.
    /// </summary>
    public bool HasKeys => Keys is not null;

    /// <summary>Gets the configuration keys, for <see cref="ConfigChecker.CompareWithBase"/>.</summary>
    internal ConfigKeys? Keys { get; }
}

/// <summary>
/// Checks configuration files for <c>devkit config check</c>, and compares an <c>appsettings.{Environment}.json</c> file
/// with the <c>appsettings.json</c> it overrides. Only keys and positions are reported, never values.
/// </summary>
/// <remarks>
/// <para>
/// A file named <c>appsettings*.json</c> is read as .NET loads configuration (see <see cref="JsonConfigurationFile"/>):
/// as JSONC, with an object at the top level and no configuration key set twice in any spelling. Any other file is
/// checked for its syntax, as JSONC when it is named <c>launchSettings.json</c> or <c>*.jsonc</c> or when JSONC is asked
/// for, and as strict JSON otherwise; a property name repeated in one object is reported too, since JSON readers keep
/// only one of the values.
/// </para>
/// </remarks>
public static class ConfigChecker
{
    /// <summary>The file that <c>appsettings.{Environment}.json</c> files override.</summary>
    public const string BaseFileName = "appsettings.json";

    private const string EnvironmentFilePrefix = "appsettings.";

    private const string JsonExtension = ".json";

    /// <summary>Checks one file.</summary>
    /// <param name="bytes">The file's content.</param>
    /// <param name="path">The file's path or name; only the name counts, to decide how the file is read.</param>
    /// <param name="jsonc">Whether to read a file that is not <c>appsettings*.json</c> as JSONC whatever its name.</param>
    public static ConfigFileResult Check(ReadOnlyMemory<byte> bytes, string path, bool jsonc = false)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (Jsonc.IsAppSettingsFileName(path))
        {
            return CheckConfiguration(bytes);
        }

        return CheckJson(bytes, jsonc || Jsonc.IsJsoncFileName(path) ? JsonSyntax.Jsonc : JsonSyntax.Strict);
    }

    /// <summary>
    /// Gets whether a file is named like an environment's configuration, such as <c>appsettings.Development.json</c>:
    /// <c>appsettings.</c>, an environment name, then <c>.json</c>. Only the file name counts, and case is ignored.
    /// </summary>
    public static bool IsEnvironmentFileName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = Path.GetFileName(path.AsSpan());
        return name.Length > EnvironmentFilePrefix.Length + JsonExtension.Length
            && name.StartsWith(EnvironmentFilePrefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reports each key that an environment's file sets but its base file does not have, ignoring case as .NET does. Such
    /// a key adds a setting instead of overriding one, so a misspelt override leaves the base value in effect without a
    /// word. A key counts as present when the base file sets it or has a section of that name, and two kinds of key are
    /// never reported: a new item of an array that the base file has (an environment may list more items), and a key
    /// below one that the base file sets to an empty object, an empty array or <c>null</c> (a placeholder for the
    /// environments to fill in).
    /// </summary>
    /// <param name="environmentFile">The checked <c>appsettings.{Environment}.json</c>.</param>
    /// <param name="baseFile">The checked <c>appsettings.json</c> beside it.</param>
    /// <param name="baseFileName">The base file's name as the messages should give it.</param>
    /// <returns>The problems, in document order; none when either file has no keys to compare (see <see cref="ConfigFileResult.HasKeys"/>).</returns>
    public static IReadOnlyList<ConfigProblem> CompareWithBase(
        ConfigFileResult environmentFile, ConfigFileResult baseFile, string baseFileName = BaseFileName)
    {
        ArgumentNullException.ThrowIfNull(environmentFile);
        ArgumentNullException.ThrowIfNull(baseFile);
        ArgumentNullException.ThrowIfNull(baseFileName);

        if (environmentFile.Keys is null || baseFile.Keys is null)
        {
            return [];
        }

        var problems = new List<ConfigProblem>();
        foreach (var key in environmentFile.Keys.Entries)
        {
            if (!baseFile.Keys.Covers(key.Key))
            {
                problems.Add(new ConfigProblem(
                    ConfigRules.EnvKeyNotInBase,
                    $"The key '{key.Key}' is not in {baseFileName}: if it is meant to override a setting, check its spelling; "
                    + $"if it adds a setting, declare it in {baseFileName} too.",
                    key.Line,
                    key.Column,
                    key.Key));
            }
        }

        return problems;
    }

    private static ConfigFileResult CheckConfiguration(ReadOnlyMemory<byte> bytes)
    {
        if (!TryDecode(bytes, JsonSyntax.Jsonc, out var json, out var failure))
        {
            return failure;
        }

        var lines = new JsonLineMap(json.Span);
        var result = JsonConfigurationFile.Read(json);
        var problems = result.Problems
            .Select(problem => new ConfigProblem(
                RuleOf(problem.Kind),
                problem.Message,
                problem.Line,
                problem.Line is { } line && problem.Position is { } position ? lines.Column(json.Span, line, position) : null,
                problem.Key))
            .ToList();

        // Keys can be compared when .NET could read the file as an object; a duplicate key does not stop that.
        var comparable = result.Problems.All(problem => problem.Kind is not (
            JsonConfigurationProblemKind.InvalidJson or JsonConfigurationProblemKind.InvalidEncoding or JsonConfigurationProblemKind.NotAnObject));
        return new ConfigFileResult(problems, comparable ? new ConfigKeys(result.Entries, json.Span, lines) : null);
    }

    private static ConfigFileResult CheckJson(ReadOnlyMemory<byte> bytes, JsonSyntax syntax)
    {
        if (!TryDecode(bytes, syntax, out var json, out var failure))
        {
            return failure;
        }

        var lines = new JsonLineMap(json.Span);
        try
        {
            using var document = JsonTools.ParseDocument(json, syntax);
        }
        catch (JsonException ex)
        {
            var message = JsonValidationResult.MessageOf(ex);
            if (ex is JsoncOnlyException)
            {
                message += " It is valid JSONC, though: --jsonc allows comments and trailing commas.";
            }

            var line = (ex.LineNumber ?? 0) + 1;
            var column = lines.Column(json.Span, line, (ex.BytePositionInLine ?? 0) + 1);
            return new ConfigFileResult([new ConfigProblem(ConfigRules.InvalidJson, message, line, column)]);
        }

        return new ConfigFileResult(FindRepeatedNames(json.Span, syntax, lines));
    }

    /// <summary>Turns the file's bytes into UTF-8 text, or into a result with the encoding problem.</summary>
    private static bool TryDecode(ReadOnlyMemory<byte> bytes, JsonSyntax syntax, out ReadOnlyMemory<byte> json, out ConfigFileResult failure)
    {
        try
        {
            json = JsonText.ToUtf8(bytes, syntax);
            failure = null!;
            return true;
        }
        catch (JsonException ex)
        {
            // The position counts the bytes of the valid text before the error, which is ASCII in all but rare cases.
            json = default;
            var position = (ex.BytePositionInLine ?? 0) + 1;
            failure = new ConfigFileResult(
                [new ConfigProblem(ConfigRules.InvalidEncoding, JsonValidationResult.MessageOf(ex), (ex.LineNumber ?? 0) + 1, position)]);
            return false;
        }
    }

    private static string RuleOf(JsonConfigurationProblemKind kind) => kind switch
    {
        JsonConfigurationProblemKind.InvalidJson => ConfigRules.InvalidJson,
        JsonConfigurationProblemKind.InvalidEncoding => ConfigRules.InvalidEncoding,
        JsonConfigurationProblemKind.NotAnObject => ConfigRules.NotAnObject,
        JsonConfigurationProblemKind.DuplicateKey => ConfigRules.DuplicateKey,
        _ => ConfigRules.InvalidString,
    };

    /// <summary>Reports each property name that an object of valid JSON (or JSONC) repeats, by its JSONPath.</summary>
    private static List<ConfigProblem> FindRepeatedNames(ReadOnlySpan<byte> json, JsonSyntax syntax, JsonLineMap lines)
    {
        var problems = new List<ConfigProblem>();
        var reader = new Utf8JsonReader(json, syntax == JsonSyntax.Jsonc ? Jsonc.ReaderOptions : default);
        var containers = new Stack<Container>();
        var memberPath = JsonDiff.RootPath;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    var container = containers.Peek();
                    var name = ReadName(ref reader);
                    memberPath = JsonDiff.MemberPath(container.Path, name);
                    var (line, position) = lines.Locate(reader.TokenStartIndex);
                    if (!container.Names!.TryAdd(name, line + 1))
                    {
                        problems.Add(new ConfigProblem(
                            ConfigRules.DuplicateKey,
                            $"The property {memberPath} is set more than once in its object; it is first set at line "
                            + $"{container.Names[name]}. Most JSON readers keep only the last value.",
                            line + 1,
                            lines.Column(json, line + 1, position + 1),
                            memberPath));
                    }

                    continue;

                case JsonTokenType.EndObject or JsonTokenType.EndArray:
                    containers.Pop();
                    continue;
            }

            // A value: the member just named, an array's next item, or the root.
            var path = containers.TryPeek(out var parent)
                ? parent.Names is null ? JsonDiff.IndexPath(parent.Path, parent.Count++) : memberPath
                : JsonDiff.RootPath;
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                containers.Push(new Container(
                    path, reader.TokenType == JsonTokenType.StartObject ? new Dictionary<string, long>(StringComparer.Ordinal) : null));
            }
        }

        return problems;
    }

    private static string ReadName(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // An unpaired surrogate escape such as "\uD800": compare the name as written.
            return Encoding.UTF8.GetString(reader.ValueSpan);
        }
    }

    /// <summary>An open object (with the names it has so far, and the line each was first set on) or array.</summary>
    private sealed class Container(string path, Dictionary<string, long>? names)
    {
        public string Path { get; } = path;

        public Dictionary<string, long>? Names { get; } = names;

        public int Count { get; set; }
    }
}

/// <summary>A configuration key, where it is set, and nothing of its value.</summary>
/// <param name="Key">The key, such as <c>Logging:LogLevel:Default</c>.</param>
/// <param name="Line">The 1-based line of the property name or array item that sets it.</param>
/// <param name="Column">The 1-based column in characters.</param>
internal sealed record ConfigKey(string Key, long Line, long Column);

/// <summary>The keys of a configuration file, arranged to answer <see cref="Covers"/>.</summary>
internal sealed class ConfigKeys
{
    private const char Delimiter = ':';

    // Every key and every section above one, such as "Logging" and "Logging:LogLevel" for "Logging:LogLevel:Default".
    private readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);

    // Keys set to an empty object or array, or to null (or to an empty string, which .NET cannot tell from an empty array).
    private readonly HashSet<string> _placeholders = new(StringComparer.OrdinalIgnoreCase);

    // Sections that hold an array: a section with a child named like an index, such as "Serilog:WriteTo" for "Serilog:WriteTo:0:Name".
    private readonly HashSet<string> _arrays = new(StringComparer.OrdinalIgnoreCase);

    public ConfigKeys(IReadOnlyList<JsonConfigurationEntry> entries, ReadOnlySpan<byte> json, JsonLineMap lines)
    {
        var keys = new List<ConfigKey>(entries.Count);
        foreach (var entry in entries)
        {
            keys.Add(new ConfigKey(entry.Key, entry.Line, lines.Column(json, entry.Line, entry.Position)));
            _known.Add(entry.Key);
            if (string.IsNullOrEmpty(entry.Value))
            {
                _placeholders.Add(entry.Key);
            }

            for (var end = entry.Key.IndexOf(Delimiter, StringComparison.Ordinal); end >= 0; end = entry.Key.IndexOf(Delimiter, end + 1))
            {
                var section = entry.Key[..end];
                _known.Add(section);
                if (IsIndex(NextName(entry.Key, end)))
                {
                    _arrays.Add(section);
                }
            }
        }

        Entries = keys;
    }

    /// <summary>Gets the keys in the order the file first sets them.</summary>
    public IReadOnlyList<ConfigKey> Entries { get; }

    /// <summary>
    /// Gets whether <paramref name="key"/>, set by a file that overrides this one, overrides something here rather than
    /// adding a new key; see <see cref="ConfigChecker.CompareWithBase"/>.
    /// </summary>
    public bool Covers(string key)
    {
        if (_known.Contains(key))
        {
            return true;
        }

        // The nearest section above the key that this file has decides.
        for (var end = key.LastIndexOf(Delimiter); end > 0; end = key.LastIndexOf(Delimiter, end - 1))
        {
            var section = key[..end];
            if (_known.Contains(section))
            {
                return _placeholders.Contains(section) || (_arrays.Contains(section) && IsIndex(NextName(key, end)));
            }
        }

        return false;
    }

    /// <summary>Gets the name that follows the delimiter at <paramref name="delimiter"/>.</summary>
    private static ReadOnlySpan<char> NextName(string key, int delimiter)
    {
        var rest = key.AsSpan(delimiter + 1);
        var end = rest.IndexOf(Delimiter);
        return end < 0 ? rest : rest[..end];
    }

    // .NET's configuration binder reads such names as array indexes.
    private static bool IsIndex(ReadOnlySpan<char> name) => !name.IsEmpty && !name.ContainsAnyExceptInRange('0', '9');
}
