using System.ComponentModel;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

class ProfileSettings : CommandSettings
{
    [Description("Profile name (defaults to current directory name).")]
    [CommandArgument(0, "[profile-name]")]
    public string? ProfileName { get; init; }
}
