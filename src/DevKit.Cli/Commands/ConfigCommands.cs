using System.CommandLine;

namespace DevKit.Cli.Commands;

/// <summary><c>devkit config</c>: commands for .NET configuration files such as <c>appsettings.json</c>.</summary>
internal static class ConfigCommands
{
    public static Command Create(CliConsole console) => new("config", "Work with config files such as appsettings.json in CI")
    {
        ConfigCheckCommand.Create(console),
        ConfigSubstituteCommand.Create(console),
    };
}
