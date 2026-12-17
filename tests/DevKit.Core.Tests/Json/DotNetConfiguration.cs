using DevKit.Core.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

namespace DevKit.Core.Tests.Json;

/// <summary>What .NET's own JSON configuration provider makes of a file: its keys and values, or the error.</summary>
/// <param name="Data">The keys and values, in the provider's order; <see langword="null"/> when loading failed.</param>
/// <param name="Error">Why loading failed, without the "Failed to load configuration from file" wrapper.</param>
internal sealed record DotNetConfiguration(IReadOnlyList<KeyValuePair<string, string?>>? Data, Exception? Error)
{
    /// <summary>
    /// Loads <paramref name="bytes"/> the way an app loads <c>appsettings.json</c>: written to a file and read with
    /// <c>new ConfigurationBuilder().AddJsonFile(...).Build()</c>, through a source that only makes the provider's data
    /// visible.
    /// </summary>
    public static DotNetConfiguration Load(byte[] bytes)
    {
        var directory = Path.Combine(Path.GetTempPath(), "devkit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "appsettings.json"), bytes);
            using var files = new PhysicalFileProvider(directory);
            var source = new VisibleJsonSource { Path = "appsettings.json", FileProvider = files, Optional = false };
            try
            {
                var root = new ConfigurationBuilder().Add(source).Build();
                var data = root.Providers.OfType<VisibleJsonProvider>().Single().Snapshot;
                return new DotNetConfiguration([.. data], null);
            }
            catch (InvalidDataException ex) when (ex.InnerException is not null)
            {
                // FileConfigurationProvider wraps every failure in "Failed to load configuration from file '...'".
                return new DotNetConfiguration(null, ex.InnerException);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Asserts that DevKit.Core reads <paramref name="bytes"/> as .NET does; see the class comment of <see cref="JsonConfigurationDifferentialTests"/>.</summary>
    public static async Task AssertAgreesAsync(byte[] bytes, string name)
    {
        var dotnet = Load(bytes);
        var devkit = await JsonConfigurationFile.ReadAsync(new MemoryStream(bytes), TestContext.Current.CancellationToken);

        if (dotnet.Error is null)
        {
            devkit.Problems.ShouldBeEmpty($"{name}: .NET loads it");
            devkit.Entries.Select(entry => KeyValuePair.Create(entry.Key, entry.Value)).ShouldBe(dotnet.Data!, $"{name}: keys and values");
            return;
        }

        devkit.Problems.ShouldNotBeEmpty($"{name}: .NET fails with {dotnet.Error.GetType().Name}: {dotnet.Error.Message}");
        var first = devkit.Problems[0];
        switch (dotnet.Error)
        {
            case FormatException { InnerException: System.Text.Json.JsonException json }:
                // "Could not parse the JSON file.": the same parser error, at the same place, unless the file has no
                // value at all, where devkit words it differently and points at the start.
                first.Kind.ShouldBe(JsonConfigurationProblemKind.InvalidJson, name);
                if (!json.Message.Contains("does not contain any JSON tokens", StringComparison.Ordinal))
                {
                    (first.Line, first.Position).ShouldBe((json.LineNumber + 1, json.BytePositionInLine + 1), $"{name}: {json.Message}");
                    first.Message.ShouldBe(JsonValidationResult.MessageOf(json), name);
                }
                else
                {
                    first.Message.ShouldBeOneOf("The input is empty.", "The input has only comments, no JSON value.");
                }

                break;

            case FormatException duplicate when duplicate.Message.StartsWith("A duplicate key '", StringComparison.Ordinal):
                first.Kind.ShouldBe(JsonConfigurationProblemKind.DuplicateKey, name);
                var key = duplicate.Message["A duplicate key '".Length..duplicate.Message.LastIndexOf("' was found.", StringComparison.Ordinal)];
                first.Key.ShouldBe(key, name);
                first.Message.ShouldStartWith(duplicate.Message[..^1], customMessage: name); // .NET's sentence, then where
                break;

            case FormatException notAnObject when notAnObject.Message.StartsWith("Top-level JSON element", StringComparison.Ordinal):
                first.Kind.ShouldBe(JsonConfigurationProblemKind.NotAnObject, name);
                first.Message.ShouldBe(notAnObject.Message, name);
                break;

            case InvalidOperationException:
                // System.Text.Json cannot turn an unpaired surrogate escape into a string.
                first.Kind.ShouldBe(JsonConfigurationProblemKind.InvalidString, name);
                break;

            default:
                throw new ShouldAssertException($"{name}: .NET failed in an unexpected way: {dotnet.Error}");
        }
    }

    private sealed class VisibleJsonSource : JsonConfigurationSource
    {
        public override IConfigurationProvider Build(IConfigurationBuilder builder)
        {
            EnsureDefaults(builder);
            return new VisibleJsonProvider(this);
        }
    }

    /// <summary>The real JSON provider; it only exposes the data its <c>Load</c> produced.</summary>
    private sealed class VisibleJsonProvider(JsonConfigurationSource source) : JsonConfigurationProvider(source)
    {
        public IDictionary<string, string?> Snapshot => Data;
    }
}
