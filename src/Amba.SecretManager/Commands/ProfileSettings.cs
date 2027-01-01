using System.ComponentModel;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

class ProfileSettings : ProviderSettings
{
    [Description("Explicit profile name.")]
    [CommandArgument(0, "<profile-name>")]
    public required string ProfileName { get; init; }
}
