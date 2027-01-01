using Spectre.Console;
using Spectre.Console.Cli;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Commands;

sealed class ListCommand(SecretStorageService service, IAnsiConsole console) : Command
{
    public override int Execute(CommandContext context, CancellationToken cancellationToken)
    {
        var profiles = service.ListProfiles().ToList();

        if (profiles.Count == 0)
        {
            console.MarkupLine("[yellow]No profiles saved.[/]");
            return 0;
        }

        foreach (var profile in profiles)
            console.MarkupLineInterpolated($"  {profile}");

        return 0;
    }
}
