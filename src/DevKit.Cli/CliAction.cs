using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevKit.Core.Json;

namespace DevKit.Cli;

/// <summary>Runs a command body and turns the exceptions it can expect into messages and exit codes.</summary>
internal static class CliAction
{
    /// <summary>Sets <paramref name="body"/> as the command's action.</summary>
    public static void Set(Command command, CliConsole console, Func<ParseResult, CancellationToken, Task<int>> body) =>
        command.SetAction((parseResult, cancellationToken) => RunAsync(console, () => body(parseResult, cancellationToken)));

    /// <summary>Runs <paramref name="body"/>, mapping expected failures to the documented exit codes.</summary>
    public static async Task<int> RunAsync(CliConsole console, Func<Task<int>> body)
    {
        try
        {
            return await body();
        }
        catch (OperationCanceledException)
        {
            return Fail(console, "cancelled", ExitCodes.Cancelled);
        }
        catch (UsageException ex)
        {
            return Fail(console, ex.Message, ExitCodes.Usage);
        }
        catch (DecoderFallbackException)
        {
            // Derives from ArgumentException, but it is bad input data, not a usage error.
            return Fail(
                console,
                "the input is not UTF-8 text; convert it first, for example with iconv -f WINDOWS-1252 -t UTF-8",
                ExitCodes.Failure);
        }
        catch (ArgumentException ex)
        {
            return Fail(console, MessageWithoutParameter(ex), ExitCodes.Usage);
        }
        catch (JsonException ex)
        {
            return Fail(console, JsonValidationResult.FromException(ex).Describe(), ExitCodes.Failure);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or RegexMatchTimeoutException)
        {
            return Fail(console, ex.Message, ExitCodes.Failure);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(console, ex.Message, ExitCodes.IOError);
        }
    }

    private static int Fail(CliConsole console, string message, int exitCode)
    {
        console.Error.WriteLine($"error: {message}");
        return exitCode;
    }

    private static string MessageWithoutParameter(ArgumentException ex) =>
        ex.ParamName is null ? ex.Message : ex.Message.Replace($" (Parameter '{ex.ParamName}')", string.Empty, StringComparison.Ordinal);
}
