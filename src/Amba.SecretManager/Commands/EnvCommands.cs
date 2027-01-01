using System.ComponentModel;
using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class LsSettings : ProviderSettings
{
    [Description("Profile, folder or env file, for example logbook-dev/backend/.env")]
    [CommandArgument(0, "[path]")]
    public string? Path { get; init; }
}

class KeySettings : ProviderSettings
{
    [Description("Profile, env file and key, for example logbook-dev/backend/.env:DB_CONNECTION")]
    [CommandArgument(0, "<address>")]
    public required string Address { get; init; }
}

sealed class SetSettings : KeySettings
{
    [Description("Read one line from standard input instead of prompting.")]
    [CommandOption("--stdin")]
    public bool Stdin { get; init; }
}

sealed class LsCommand(Func<string?, SecretStorageService> openStorage, IAnsiConsole console) : Command<LsSettings>
{
    public override int Execute(CommandContext context, LsSettings settings, CancellationToken cancellationToken)
    {
        var service = openStorage(settings.Provider);
        var entries = settings.Path is null ? service.ListProfiles() : service.ListEntries(settings.Path);
        var found = false;
        foreach (var entry in entries)
        {
            found = true;
            console.Profile.Out.Writer.WriteLine(new string(entry.Select(c => char.IsControl(c) ? '?' : c).ToArray()));
        }
        if (!found && settings.Path is null)
            console.WriteLine("No profiles saved.");
        return 0;
    }
}

sealed class GetCommand(Func<string?, SecretStorageService> openStorage, IAnsiConsole console) : Command<KeySettings>
{
    public override int Execute(CommandContext context, KeySettings settings, CancellationToken cancellationToken)
    {
        console.Profile.Out.Writer.WriteLine(openStorage(settings.Provider).GetValue(settings.Address));
        return 0;
    }
}

sealed class SetCommand(Func<string?, SecretStorageService> openStorage, IAnsiConsole console) : Command<SetSettings>
{
    public override int Execute(CommandContext context, SetSettings settings, CancellationToken cancellationToken)
    {
        openStorage(settings.Provider).SetValue(settings.Address, () =>
        {
            if (!settings.Stdin && console.Profile.Capabilities.Interactive)
                return console.Prompt(new TextPrompt<string>("Value:").Secret().AllowEmpty());
            if (!Console.IsInputRedirected)
                throw new InvalidOperationException("Use an interactive terminal or pipe one line with --stdin.");

            var value = Console.In.ReadLine() ?? throw new InvalidOperationException("No value provided.");
            if (Console.In.ReadLine() is not null)
                throw new InvalidOperationException("Expected a single-line value.");
            return value;
        });
        return 0;
    }
}
