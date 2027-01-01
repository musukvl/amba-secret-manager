using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Commands;

class LoadSettings : CommandSettings
{
    [Description("Profile name (defaults to current directory name).")]
    [CommandArgument(0, "[profile-name]")]
    public string? ProfileName { get; init; }
}

sealed class LoadCommand(DirectoryInfo directory, SecretStorageService service, IAnsiConsole console) : Command<LoadSettings>
{
    public override int Execute(CommandContext context, LoadSettings settings, CancellationToken cancellationToken)
    {
        var profileName = settings.ProfileName ?? directory.Name;

        if (!service.ProfileExists(profileName))
        {
            console.MarkupLine("[red]Profile not found[/]");
            return 1;
        }

        service.LoadSecrets(profileName, directory.FullName);

        console.MarkupLineInterpolated($"[green]Loaded secrets from profile '{profileName}'.[/]");
        return 0;
    }
}
