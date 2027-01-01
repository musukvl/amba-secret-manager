using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Commands;

class SaveSettings : CommandSettings
{
    [Description("Profile name (defaults to current directory name).")]
    [CommandArgument(0, "[profile-name]")]
    public string? ProfileName { get; init; }

    [Description("Allow saving an empty profile, replacing any previous contents.")]
    [CommandOption("--force")]
    public bool Force { get; init; }
}

sealed class SaveCommand(DirectoryInfo directory, SecretStorageService service, IAnsiConsole console) : Command<SaveSettings>
{
    public override int Execute(CommandContext context, SaveSettings settings, CancellationToken cancellationToken)
    {
        var profileName = settings.ProfileName ?? directory.Name;

        service.SaveSecrets(profileName, directory.FullName, settings.Force);

        console.MarkupLineInterpolated($"[green]Saved secrets to profile '{profileName}'.[/]");
        return 0;
    }
}
