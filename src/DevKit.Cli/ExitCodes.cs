namespace DevKit.Cli;

/// <summary>Process exit codes; docs/commands.md documents the same table.</summary>
internal static class ExitCodes
{
    /// <summary>The command succeeded.</summary>
    public const int Success = 0;

    /// <summary>Invalid input data, a failed check (hash mismatch, invalid JSON, a config check problem, JSON documents that differ), no match (json query; config substitute when no key matches a variable) or a regex timeout.</summary>
    public const int Failure = 1;

    /// <summary>Invalid arguments or options, or a file format a command does not support (XML or YAML for config substitute).</summary>
    public const int Usage = 2;

    /// <summary>A file or directory could not be read or written, or a file pattern matches no file.</summary>
    public const int IOError = 3;

    /// <summary>Cancelled with Ctrl+C (128 + SIGINT, the shell convention).</summary>
    public const int Cancelled = 130;
}
