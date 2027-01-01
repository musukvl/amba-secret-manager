using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class ConfigSettings : CommandSettings
{
    [Description("Setting name (storage.provider).")]
    [CommandArgument(0, "[key]")]
    public string? Key { get; init; }

    [Description("New default provider (directory or sqlcipher).")]
    [CommandArgument(1, "[value]")]
    public string? Value { get; init; }

    [Description("List default settings.")]
    [CommandOption("--list")]
    public bool List { get; init; }
}

sealed class ConfigCommand(StorageConfiguration configuration, IAnsiConsole console) : Command<ConfigSettings>
{
    public override int Execute(CommandContext context, ConfigSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Key is null)
            console.WriteLine($"{StorageConfiguration.ProviderKey}={configuration.ReadProvider()}");
        else if (settings.List || !settings.Key.Equals(StorageConfiguration.ProviderKey, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use 'amba-sm config --list' or 'amba-sm config storage.provider [value]'.");
        else if (settings.Value is null)
            console.WriteLine(configuration.ReadProvider());
        else
            configuration.WriteProvider(settings.Value);
        return 0;
    }
}
