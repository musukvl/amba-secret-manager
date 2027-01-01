using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class InitSettings : CommandSettings
{
    [Description("Set the default storage provider (directory or sqlcipher).")]
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; init; }
}

sealed class InitCommand(StorageConfiguration configuration, IAnsiConsole console) : Command<InitSettings>
{
    public override int Execute(CommandContext context, InitSettings settings, CancellationToken cancellationToken)
    {
        var provider = settings.Provider;
        if (provider is null)
        {
            provider = configuration.ReadProvider();
            if (console.Profile.Capabilities.Interactive)
                provider = console.Prompt(new TextPrompt<string>("Default provider (directory or sqlcipher)")
                    .DefaultValue(provider).AddChoices(["directory", "sqlcipher"]).HideChoices());
        }

        var (saved, hasPassword) = configuration.WriteProvider(provider, initialize: true);
        console.WriteLine($"Saved {StorageConfiguration.ProviderKey}={saved} in {configuration.ConfigPath}");
        if (saved == "sqlcipher")
        {
            if (!hasPassword)
                console.WriteLine("Existing database detected. Restore the original config or set SM_PASSWORD.");
            else if (Environment.GetEnvironmentVariable("SM_PASSWORD") is not null)
                console.WriteLine("SM_PASSWORD is set. It overrides the saved password, including on the first write.");
            else
                console.WriteLine("Back up the private config securely. SM_PASSWORD overrides its password.");
        }
        return 0;
    }
}
