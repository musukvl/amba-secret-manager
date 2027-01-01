using Spectre.Console;
using Spectre.Console.Cli;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Commands;

sealed class LoadCommand(DirectoryInfo directory, SecretStorageService service, IAnsiConsole console) : Command<ProfileSettings>
{
    public override int Execute(CommandContext context, ProfileSettings settings, CancellationToken cancellationToken)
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
