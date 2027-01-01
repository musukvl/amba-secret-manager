using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class CreateCommand(Func<string?, SecretStorageService> openStorage, IAnsiConsole console) : Command<ProfileSettings>
{
    public override int Execute(CommandContext context, ProfileSettings settings, CancellationToken cancellationToken)
    {
        openStorage(settings.Provider).CreateProfile(settings.ProfileName);
        console.WriteLine($"Created empty profile '{settings.ProfileName}'.");
        return 0;
    }
}
