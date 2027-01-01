using System.ComponentModel;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

class ProviderSettings : CommandSettings
{
    [Description("Storage provider (directory or sqlcipher). Overrides the default for this command.")]
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; init; }
}
