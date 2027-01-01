using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class DiffCommand(DirectoryInfo directory, Func<string?, SecretStorageService> openStorage, IAnsiConsole console)
    : Command<ProfileSettings>
{
    public override int Execute(CommandContext context, ProfileSettings settings, CancellationToken cancellationToken)
    {
        var profile = settings.ProfileName;
        var changes = openStorage(settings.Provider).Diff(profile, directory.FullName);
        var output = console.Profile.Out.Writer;
        output.WriteLine($"Save preview for '{profile}' (stored -> local)");
        foreach (var line in changes)
            output.WriteLine(new string(line.Select(c => char.IsControl(c) ? '?' : c).ToArray()));
        return 0;
    }
}
