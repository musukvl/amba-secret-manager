using System.Security.Cryptography;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager;

internal sealed class StorageConfiguration
{
    public const string ProviderKey = "storage.provider";
    public string Root { get; }
    private string ConfigDirectory { get; }
    public string ConfigPath => Path.Combine(ConfigDirectory, ".config");
    public string ProfilesPath => Path.Combine(Root, "profiles");
    private string LegacyProfilesPath => Path.Combine(Path.GetDirectoryName(Root)!, ".secret-profiles");

    public StorageConfiguration(string? configuredHome)
    {
        var home = configuredHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(home) || !Directory.Exists(home) || new DirectoryInfo(home).Parent is null)
            throw new InvalidOperationException("Cannot determine a valid home directory. Set AMBA_SM_HOME to an existing absolute directory.");

        var fullHome = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        PrivateFiles.RejectLink(fullHome);
        Root = PrivateFiles.ResolvePath(fullHome, ".amba-secret-manager");
        ConfigDirectory = OperatingSystem.IsLinux()
            ? PrivateFiles.ResolvePath(fullHome, Path.Combine(".config", "amba-secret-manager"))
            : Root;
    }

    private static string Validate(string provider) => provider.ToLowerInvariant() switch
    {
        "directory" => "directory",
        "sqlcipher" => "sqlcipher",
        _ => throw new InvalidOperationException("Invalid provider. Use directory or sqlcipher for --provider, SM_PROVIDER or storage.provider.")
    };

    public string ReadProvider() => Read().Provider;

    private string CurrentConfigPath()
    {
        PrivateFiles.RejectLink(ConfigPath);
        return OperatingSystem.IsLinux() && !Path.Exists(ConfigPath)
            ? PrivateFiles.ResolvePath(Root, ".config")
            : ConfigPath;
    }

    public void CopyConfigTo(StorageConfiguration destination)
    {
        using var input = File.OpenRead(CurrentConfigPath());
        PrivateFiles.EnsureDirectory(destination.ConfigDirectory);
        using var output = PrivateFiles.Create(destination.ConfigPath);
        input.CopyTo(output);
    }

    private (string Provider, string? Password) Read()
    {
        var path = CurrentConfigPath();

        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ("directory", null);
        }

        var entries = lines.Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith(';')).ToArray();
        if (entries.Length is not (2 or 4) || !entries[0].Equals("[storage]", StringComparison.OrdinalIgnoreCase))
            throw InvalidConfig();

        var provider = Validate(Value(entries[1], "provider"));
        if (entries.Length == 2)
            return (provider, null);
        if (!entries[2].Equals("[sqlcipher]", StringComparison.OrdinalIgnoreCase))
            throw InvalidConfig();
        return (provider, Value(entries[3], "password"));

        string Value(string line, string name)
        {
            if (line.Split('=', 2, StringSplitOptions.TrimEntries) is [var key, { Length: > 0 } value] &&
                key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return value;
            throw InvalidConfig();
        }

        InvalidOperationException InvalidConfig() => new($"Invalid configuration in '{path}'. Check the file or restore a backup.");
    }

    public (string Provider, bool HasPassword) WriteProvider(string provider, bool initialize = false) =>
        WriteConfig(Validate(provider), initialize);

    private (string Provider, bool HasPassword) WriteConfig(string? provider, bool initialize)
    {
        PrivateFiles.EnsureDirectory(ConfigDirectory, restrictExisting: true);
        using var configLock = new FileStream(Path.Combine(ConfigDirectory, ".config.lock"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        var (current, password) = Read();
        if (initialize)
        {
            PrivateFiles.EnsureDirectory(Root, restrictExisting: true);
            if (provider is null or "sqlcipher" && password is null &&
                !Path.Exists(ProfilesPath + ".db") && !Path.Exists(LegacyProfilesPath + ".db"))
                password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        }

        provider ??= current;
        var temporary = Path.Combine(ConfigDirectory, $".config-{Guid.NewGuid():N}.tmp");
        var file = PrivateFiles.Create(temporary);
        try
        {
            using (var writer = new StreamWriter(file))
            {
                writer.WriteLine("[storage]");
                writer.WriteLine($"    provider = {provider}");
                if (password is not null)
                {
                    writer.WriteLine();
                    writer.WriteLine("[sqlcipher]");
                    writer.WriteLine($"    password = {password}");
                }
            }
            File.Move(temporary, ConfigPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return (provider, password is not null);
    }

    public string ResolveProvider(string? provider) =>
        Validate(provider ?? Environment.GetEnvironmentVariable("SM_PROVIDER") ?? ReadProvider());

    public IProfileStorage Open(string? provider, bool initializeSqlCipher = false)
    {
        var selected = ResolveProvider(provider);
        var suffix = selected == "sqlcipher" ? ".db" : "";
        var path = ProfilesPath + suffix;
        var legacy = LegacyProfilesPath + suffix;
        if (!Path.Exists(path) && Path.Exists(legacy))
            throw new InvalidOperationException($"Found legacy storage at '{legacy}'. Back it up and move it to '{path}' before continuing.");

        if (selected == "directory")
            return new DirectoryProfileStorage(path);

        var password = Environment.GetEnvironmentVariable("SM_PASSWORD") ?? Read().Password;
        if (initializeSqlCipher && password is null && !Path.Exists(path))
        {
            WriteConfig(provider: null, initialize: true);
            password = Read().Password;
        }
        return new SqlCipherProfileStorage(path, password);
    }
}
