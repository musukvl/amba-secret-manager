using System.ComponentModel;
using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class ConvertSettings : CommandSettings
{
    [Description("Source provider (defaults to the selected provider).")]
    [CommandOption("--from|--provider <PROVIDER>")]
    public string? From { get; init; }

    [Description("Destination provider (directory writes plaintext, sqlcipher encrypts).")]
    [CommandOption("--to <PROVIDER>")]
    public string To { get; init; } = null!;

    [Description("Replace profiles with matching names in the destination.")]
    [CommandOption("--force")]
    public bool Force { get; init; }
}

sealed class ConvertCommand(StorageConfiguration configuration, IAnsiConsole console) : Command<ConvertSettings>
{
    public override int Execute(CommandContext context, ConvertSettings settings, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.To))
            throw new InvalidOperationException("Specify --to directory or --to sqlcipher.");

        var from = configuration.ResolveProvider(settings.From);
        var to = configuration.ResolveProvider(settings.To);
        if (from == to)
            throw new InvalidOperationException("Source and destination providers must be different.");

        var source = configuration.Open(from);
        using var sourceLifetime = source as IDisposable;
        var profiles = ProfileTransfer.GetProfiles(source);
        var destination = configuration.Open(to, initializeSqlCipher: true);
        using var destinationLifetime = destination as IDisposable;
        if (to == "directory")
            console.WriteLine("The directory provider stores plaintext files.");

        ProfileTransfer.Copy(source, destination, profiles, settings.Force);
        var count = profiles.Length == 1 ? "1 profile" : $"{profiles.Length} profiles";
        console.WriteLine($"Copied {count} from {from} to {to}. The default provider is unchanged.");
        if (to == "sqlcipher" && Environment.GetEnvironmentVariable("SM_PASSWORD") is null)
            console.WriteLine("Keep a secure backup of the private config containing the password.");
        return 0;
    }
}
