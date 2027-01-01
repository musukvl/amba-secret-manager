using System.ComponentModel;
using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class BackupSettings : ProviderSettings
{
    [Description("Parent directory for the new backup (defaults to ~/.amba-secret-manager/backups).")]
    [CommandArgument(0, "[destination]")]
    public string? Destination { get; init; }

    [Description("Include the private config and its plaintext password, if stored.")]
    [CommandOption("--include-config")]
    public bool IncludeConfig { get; init; }
}

sealed class BackupCommand(StorageConfiguration configuration, DirectoryInfo directory, IAnsiConsole console)
    : Command<BackupSettings>
{
    public override int Execute(CommandContext context, BackupSettings settings, CancellationToken cancellationToken)
    {
        var provider = configuration.ResolveProvider(settings.Provider);
        var source = configuration.Open(provider);
        using var lifetime = source as IDisposable;
        var profiles = ProfileTransfer.GetProfiles(source);

        var parent = settings.Destination is null
            ? Path.Combine(configuration.Root, "backups")
            : Path.GetFullPath(settings.Destination, directory.FullName);
        for (var ancestor = new DirectoryInfo(Path.TrimEndingDirectorySeparator(parent)); ancestor is not null; ancestor = ancestor.Parent)
        {
            PrivateFiles.RejectLink(ancestor.FullName);
            if (ancestor.FullName.Equals(configuration.ProfilesPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot create a backup inside the profile store.");
            if (ancestor.FullName == configuration.Root)
                break;
        }

        var path = Path.Combine(parent, $"{provider}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}Z");
        var staging = Path.Combine(parent, $"{ProfileName.WorkPrefix}backup-{Guid.NewGuid():N}");
        PrivateFiles.EnsureDirectory(staging);
        try
        {
            var backup = new StorageConfiguration(staging);
            if (settings.IncludeConfig)
                configuration.CopyConfigTo(backup);

            IProfileStorage destination = source is SqlCipherProfileStorage database
                ? database.CreateBackupStore(backup.ProfilesPath + ".db")
                : new DirectoryProfileStorage(backup.ProfilesPath);
            using (destination as IDisposable)
                ProfileTransfer.Copy(source, destination, profiles);
            Directory.Move(staging, path);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }

        console.WriteLine(profiles.Length == 1 ? "Backed up 1 profile." : $"Backed up {profiles.Length} profiles.");
        if (settings.IncludeConfig)
            console.WriteLine("Backup includes the private config. Environment overrides are excluded.");
        else if (provider == "sqlcipher")
            console.WriteLine("Keep the database password separately. The config was excluded.");
        console.Profile.Out.Writer.WriteLine(path);
        return 0;
    }
}
