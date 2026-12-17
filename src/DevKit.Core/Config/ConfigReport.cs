using System.Globalization;
using System.Text;
using System.Text.Json;
using DevKit.Core.Json;

namespace DevKit.Core.Config;

/// <summary>How <see cref="ConfigReport.WriteAsync"/> writes its report.</summary>
public enum ConfigReportFormat
{
    /// <summary>One <c>path:line:column: rule: message</c> line per problem, then a summary line.</summary>
    Text,

    /// <summary>One indented JSON object: <c>{"filesChecked": n, "problems": [...]}</c>.</summary>
    Json,

    /// <summary>
    /// GitHub Actions <c>::error</c> workflow commands, which show each problem as an annotation on the file and line,
    /// then the summary line.
    /// </summary>
    GitHub,

    /// <summary>
    /// Azure Pipelines <c>##vso[task.logissue]</c> logging commands, which list each problem as an error of the run,
    /// then the summary line.
    /// </summary>
    AzurePipelines,
}

/// <summary>One checked file and its problems, for <see cref="ConfigReport.WriteAsync"/>.</summary>
/// <param name="Path">The path to show, relative to the directory the check ran in, with <c>/</c> separators.</param>
/// <param name="Problems">The file's problems; empty for a file without any.</param>
public sealed record ConfigFileReport(string Path, IReadOnlyList<ConfigProblem> Problems);

/// <summary>Writes the outcome of <c>devkit config check</c> in each <see cref="ConfigReportFormat"/>.</summary>
/// <remarks>
/// Paths and messages come from the files being checked, so the text formats write control characters in them as
/// escapes such as <c>\n</c>, and break up <c>##vso[</c>: a key with a line break or a logging command in it cannot
/// start a workflow command of its own in a CI log.
/// </remarks>
public static class ConfigReport
{
    private const string AzurePipelinesCommandPrefix = "##vso[";

    /// <summary>Writes the report for <paramref name="files"/>, every file checked, to <paramref name="output"/> as UTF-8.</summary>
    public static async Task WriteAsync(
        Stream output, ConfigReportFormat format, IReadOnlyList<ConfigFileReport> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(files);

        if (format == ConfigReportFormat.Json)
        {
            await WriteJsonAsync(output, files, cancellationToken).ConfigureAwait(false);
            return;
        }

        var text = new StringBuilder();
        foreach (var file in files)
        {
            foreach (var problem in file.Problems)
            {
                text.Append(format switch
                {
                    ConfigReportFormat.GitHub => GitHubAnnotation(file.Path, problem),
                    ConfigReportFormat.AzurePipelines => AzurePipelinesIssue(file.Path, problem),
                    _ => TextLine(file.Path, problem),
                }).Append('\n');
            }
        }

        text.Append(Summary(files)).Append('\n');
        await output.WriteAsync(Encoding.UTF8.GetBytes(text.ToString()), cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the summary line, such as <c>Checked 3 files: 2 problems in 1 file.</c></summary>
    public static string Summary(IReadOnlyList<ConfigFileReport> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var problems = files.Sum(file => file.Problems.Count);
        var checkedFiles = Count(files.Count, "file", "files");
        return problems == 0
            ? $"Checked {checkedFiles}: no problems found."
            : $"Checked {checkedFiles}: {Count(problems, "problem", "problems")} in {Count(files.Count(file => file.Problems.Count > 0), "file", "files")}.";
    }

    /// <summary>Gets a problem as a <c>path:line:column: rule: message</c> line.</summary>
    public static string TextLine(string path, ConfigProblem problem)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(problem);

        var where = problem.Line is null ? Printable(path) : $"{Printable(path)}:{problem.Line}:{problem.Column ?? 1}";
        return $"{where}: {problem.Rule}: {Printable(problem.Message)}";
    }

    /// <summary>
    /// Gets a problem as a GitHub Actions <c>::error file=...,line=...,col=...,title=...::message</c> workflow command,
    /// escaped as <c>@actions/core</c> escapes them.
    /// </summary>
    public static string GitHubAnnotation(string path, ConfigProblem problem)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(problem);

        var properties = new StringBuilder("file=").Append(GitHubProperty(Printable(path)));
        if (problem.Line is { } line)
        {
            properties.Append(CultureInfo.InvariantCulture, $",line={line}");
            if (problem.Column is { } column)
            {
                properties.Append(CultureInfo.InvariantCulture, $",col={column}");
            }
        }

        properties.Append(",title=").Append(GitHubProperty($"devkit config check: {problem.Rule}"));
        return $"::error {properties}::{GitHubData(Printable(problem.Message))}";
    }

    /// <summary>
    /// Gets a problem as an Azure Pipelines
    /// <c>##vso[task.logissue type=error;sourcepath=...;linenumber=...;columnnumber=...;code=...]message</c> logging
    /// command, escaped as <c>azure-pipelines-task-lib</c> escapes them.
    /// </summary>
    public static string AzurePipelinesIssue(string path, ConfigProblem problem)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(problem);

        var properties = new StringBuilder("type=error;sourcepath=").Append(AzurePipelinesProperty(Printable(path)));
        if (problem.Line is { } line)
        {
            properties.Append(CultureInfo.InvariantCulture, $";linenumber={line}");
            if (problem.Column is { } column)
            {
                properties.Append(CultureInfo.InvariantCulture, $";columnnumber={column}");
            }
        }

        properties.Append(";code=").Append(AzurePipelinesProperty(problem.Rule));
        return $"{AzurePipelinesCommandPrefix}task.logissue {properties}]{AzurePipelinesData(Printable(problem.Message))}";
    }

    private static async Task WriteJsonAsync(Stream output, IReadOnlyList<ConfigFileReport> files, CancellationToken cancellationToken)
    {
        await using (var json = new Utf8JsonWriter(output, JsonTools.CreateWriterOptions(indented: true)))
        {
            json.WriteStartObject();
            json.WriteNumber("filesChecked", files.Count);
            json.WriteStartArray("problems");
            foreach (var file in files)
            {
                foreach (var problem in file.Problems)
                {
                    json.WriteStartObject();
                    json.WriteString("path", file.Path);
                    WriteNumberIfKnown(json, "line", problem.Line);
                    WriteNumberIfKnown(json, "column", problem.Column);
                    json.WriteString("rule", problem.Rule);
                    if (problem.Key is not null)
                    {
                        json.WriteString("key", problem.Key);
                    }

                    json.WriteString("message", problem.Message);
                    json.WriteEndObject();
                }
            }

            json.WriteEndArray();
            json.WriteEndObject();
            await json.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await output.WriteAsync("\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void WriteNumberIfKnown(Utf8JsonWriter json, string name, long? value)
    {
        if (value is { } number)
        {
            json.WriteNumber(name, number);
        }
    }

    /// <summary>
    /// Writes control characters as escapes (<c>\n</c>, <c>\u001b</c>) and breaks up <c>##vso[</c>, so that text from
    /// a checked file stays on one line and cannot be read as a logging command.
    /// </summary>
    internal static string Printable(string text)
    {
        if (!text.AsSpan().ContainsAnyInRange('\0', '\u001f') && !text.Contains('\u007f', StringComparison.Ordinal)
            && !text.Contains(AzurePipelinesCommandPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            _ = c switch
            {
                '\n' => builder.Append("\\n"),
                '\r' => builder.Append("\\r"),
                '\t' => builder.Append("\\t"),
                < ' ' or '\u007f' => builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                '[' when i >= 5 && text.AsSpan(i - 5, 5).Equals("##vso", StringComparison.OrdinalIgnoreCase) => builder.Append("\\["),
                _ => builder.Append(c),
            };
        }

        return builder.ToString();
    }

    private static string GitHubData(string text) => text
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal);

    private static string GitHubProperty(string text) => GitHubData(text)
        .Replace(":", "%3A", StringComparison.Ordinal)
        .Replace(",", "%2C", StringComparison.Ordinal);

    private static string AzurePipelinesData(string text) => text
        .Replace("%", "%AZP25", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal);

    private static string AzurePipelinesProperty(string text) => AzurePipelinesData(text)
        .Replace("]", "%5D", StringComparison.Ordinal)
        .Replace(";", "%3B", StringComparison.Ordinal);

    private static string Count(int count, string singular, string plural) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? singular : plural)}");
}
