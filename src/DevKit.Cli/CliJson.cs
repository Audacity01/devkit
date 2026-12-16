using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DevKit.Cli.Commands;
using DevKit.Core.Csv;
using DevKit.Core.Urls;

namespace DevKit.Cli;

/// <summary>
/// Source-generated serialization metadata for the <c>--json</c> outputs. It is generated at compile time, so no
/// reflection is needed at run time and the native AOT build stays warning-free.
/// </summary>
[JsonSerializable(typeof(CsvStats))]
[JsonSerializable(typeof(UrlParts))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JwtDecodeOutput))]
[JsonSerializable(typeof(TimeOutput))]
internal sealed partial class CliJsonContext : JsonSerializerContext;

/// <summary>Writes the <c>--json</c> outputs: camelCase, indented, readable (relaxed) escaping, <c>\n</c> newlines.</summary>
internal static class CliJson
{
    /// <summary>Gets the context whose type metadata the commands serialize with.</summary>
    public static CliJsonContext Context { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Serializes <paramref name="value"/> to <paramref name="writer"/>, followed by a newline.</summary>
    public static void Write<T>(TextWriter writer, T value, JsonTypeInfo<T> typeInfo) =>
        writer.WriteLine(JsonSerializer.Serialize(value, typeInfo));
}
