using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

public sealed class ProfileTransferTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaTransfer_");
    private readonly DirectoryInfo _project;
    private readonly StorageConfiguration _config;
    private readonly string _home;
    private readonly string _env;

    public ProfileTransferTest()
    {
        _home = _root.CreateSubdirectory("home").FullName;
        _config = new StorageConfiguration(_home);
        _project = _root.CreateSubdirectory("project");
        _env = Path.Combine(_project.FullName, ".env");
    }

    private Task<(int ExitCode, string Output)> Run(string command, params string[] args) =>
        CliProcess.Run(_project, command, _home, _home, args: args);

    private async Task<string> Success(string command, params string[] args)
    {
        var result = await Run(command, args);
        Assert.True(result.ExitCode == 0, result.Output);
        return result.Output.Trim();
    }

    [Fact]
    public async Task Backup_CreatesIndependentPrivateCopiesOfEveryProfileWithoutConfig()
    {
        await Success("init", "--provider", "directory");
        await Success("save", "empty", "--force");
        File.WriteAllText(_env, "ORIGINAL");
        await Success("save", "prod");
        var first = await Success("backup");
        var second = await Success("backup");
        Assert.DoesNotContain("ORIGINAL", first);
        Assert.NotEqual(first, second);

        File.WriteAllText(_env, "NEW");
        await Success("save", "prod");
        var copies = Directory.GetDirectories(Path.Combine(_config.Root, "backups"));
        Assert.Equal(2, copies.Length);
        foreach (var copy in copies)
        {
            var backup = new StorageConfiguration(copy);
            Assert.False(File.Exists(backup.ConfigPath));
            Assert.False(File.Exists(backup.ProfilesPath + ".db"));
            Assert.True(Directory.Exists(Path.Combine(backup.ProfilesPath, "empty")));
            var saved = Path.Combine(backup.ProfilesPath, "prod", ".env");
            Assert.Equal("ORIGINAL", File.ReadAllText(saved));
            if (!OperatingSystem.IsWindows())
            {
                var owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                Assert.Equal(owner | UnixFileMode.UserExecute, File.GetUnixFileMode(copy));
                Assert.Equal(owner, File.GetUnixFileMode(saved));
            }
        }
        Assert.Equal("NEW", File.ReadAllText(_env));
    }

    [SqlCipherFact]
    public async Task EncryptedBackup_ExcludesConfigUnlessRequestedAndRestoresThroughAlternateHome()
    {
        await Success("init", "--provider", "sqlcipher");
        File.WriteAllText(_env, "HIDDEN");
        await Success("save", "secret");
        await Success("save", "other", "--provider", "directory");
        var original = File.ReadAllText(_config.ConfigPath);
        var password = File.ReadLines(_config.ConfigPath).Single(line => line.Contains("password = ")).Split(" = ")[1];
        var output = await Success("backup", "data only");
        var copy = Assert.Single(_project.GetDirectories("data only")).GetDirectories().Single();
        Assert.Contains(copy.FullName, output);
        var backup = new StorageConfiguration(copy.FullName);
        Assert.False(File.Exists(backup.ConfigPath));
        Assert.False(Directory.Exists(backup.ProfilesPath));
        Assert.DoesNotContain("HIDDEN", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(backup.ProfilesPath + ".db")));
        var encrypted = await CliProcess.Run(_project, "ls", copy.FullName, _home, provider: "sqlcipher", password: password);
        Assert.Equal("secret", encrypted.Output.Trim());

        var full = await Success("backup", "full", "--include-config");
        Assert.DoesNotContain(password, full + output);
        var complete = Assert.Single(_project.GetDirectories("full")).GetDirectories().Single();
        Assert.Equal(original, File.ReadAllText(new StorageConfiguration(complete.FullName).ConfigPath));
        var checkout = _root.CreateSubdirectory("checkout");
        var result = await CliProcess.Run(checkout, "load", complete.FullName, _home, args: ["secret"]);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal("HIDDEN", File.ReadAllText(Path.Combine(checkout.FullName, ".env")));
    }

    [SqlCipherFact]
    public async Task Convert_BothDirectionsPreserveBytesEmptyProfilesAndExecutableMetadata()
    {
        await Success("save", "empty", "--force");
        var secrets = _project.CreateSubdirectory(Path.Combine("api", ".secrets"));
        var file = Path.Combine(secrets.FullName, "key.bin");
        File.WriteAllBytes(file, [0, 1, 255]);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        await Success("save", "prod");
        await Success("convert", "--to", "sqlcipher");
        Assert.Equal("directory", await Success("config", "storage.provider"));
        Assert.Equal(await Success("ls"), await Success("ls", "--provider", "sqlcipher"));
        Assert.Equal(await Success("tree", "prod"), await Success("tree", "prod", "--provider", "sqlcipher"));
        Assert.Equal(["empty", "prod"], (await Success("ls")).Split(Environment.NewLine, StringSplitOptions.TrimEntries));
        var archived = Path.Combine(_root.FullName, "original");
        Directory.Move(_config.ProfilesPath, archived);
        await Success("convert", "--from", "sqlcipher", "--to", "directory");
        Assert.Equal("directory", await Success("config", "storage.provider"));
        Assert.Equal(await Success("ls", "--provider", "sqlcipher"), await Success("ls"));
        Assert.Contains("0 files", await Success("tree", "empty"));
        File.Delete(file);
        await Success("load", "prod");
        Assert.Equal(new byte[] { 0, 1, 255 }, File.ReadAllBytes(file));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(file).HasFlag(UnixFileMode.UserExecute));
    }

    [SqlCipherFact]
    public async Task Convert_RejectsConflictsBeforeWritingAndForcePreservesUnrelatedProfiles()
    {
        await Success("init", "--provider", "sqlcipher");
        File.WriteAllText(_env, "old");
        await Success("save", "z");
        await Success("save", "other");
        File.WriteAllText(_env, "new");
        await Success("save", "a", "--provider", "directory");
        await Success("save", "z", "--provider", "directory");
        var conflict = await Run("convert", "--from", "directory", "--to", "sqlcipher");
        Assert.NotEqual(0, conflict.ExitCode);
        Assert.Contains("--force", conflict.Output);
        Assert.Equal(["other", "z"], (await Success("ls")).Split(Environment.NewLine, StringSplitOptions.TrimEntries));
        await Success("load", "z");
        Assert.Equal("old", File.ReadAllText(_env));

        await Success("convert", "--provider", "directory", "--to", "sqlcipher", "--force");
        await Success("load", "z");
        Assert.Equal("new", File.ReadAllText(_env));
        await Success("load", "other");
        Assert.Equal("old", File.ReadAllText(_env));
        Assert.NotEqual(0, (await Run("convert", "--to", "directory")).ExitCode);
        Assert.False(Directory.Exists(Path.Combine(_config.ProfilesPath, "other")));
        await Success("convert", "--to", "directory", "--force");
        Assert.Equal("old", File.ReadAllText(Path.Combine(_config.ProfilesPath, "other", ".env")));
    }

    [Fact]
    public async Task EmptyOrInvalidTransfers_DoNotCreateBackupsOrChangeDefaults()
    {
        Assert.NotEqual(0, (await Run("backup")).ExitCode);
        Assert.NotEqual(0, (await Run("convert", "--to", "sqlcipher")).ExitCode);
        Assert.NotEqual(0, (await Run("convert")).ExitCode);
        Assert.NotEqual(0, (await Run("convert", "--to", "DIRECTORY", "--force")).ExitCode);
        Assert.NotEqual(0, (await Run("convert", "--to", "unknown")).ExitCode);
        Assert.False(File.Exists(_config.ConfigPath));
        Assert.False(Directory.Exists(_config.Root));
    }

    [Fact]
    public async Task Backup_RejectsOverlapAndLinksAndDoesNotPublishIncompleteCopies()
    {
        File.WriteAllText(_env, "value");
        await Success("save", "a");
        await Success("save", "z");
        Assert.NotEqual(0, (await Run("backup", Path.Combine(_config.ProfilesPath, "a"))).ExitCode);
        if (OperatingSystem.IsWindows())
            return;

        var link = Path.Combine(_project.FullName, "link");
        Directory.CreateSymbolicLink(link, _root.FullName);
        Assert.NotEqual(0, (await Run("backup", "link/nested")).ExitCode);
        Assert.False(Directory.Exists(Path.Combine(_root.FullName, "nested")));
        File.CreateSymbolicLink(Path.Combine(_config.ProfilesPath, "z", "link.env"), _env);
        Assert.NotEqual(0, (await Run("backup", "copies")).ExitCode);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_project.FullName, "copies")));
    }

    [SqlCipherFact]
    public void FailedImport_DoesNotPublishANewDatabaseOrReplaceExistingProfiles()
    {
        var path = _config.ProfilesPath + ".db";
        using var database = new SqlCipherProfileStorage(path, "test password");
        Verify(database);
        Assert.False(File.Exists(path));
        database.Save("a", []);
        Verify(database);
        var directory = new DirectoryProfileStorage(_config.ProfilesPath);
        directory.Save("a", []);
        Verify(directory);

        static void Verify(IProfileStorage destination)
        {
            var source = new MemoryProfileStorage();
            source.Save("a", [new(".env", false, () => new MemoryStream([1]))]);
            var names = destination.ListProfiles().ToArray();
            Assert.Throws<DirectoryNotFoundException>(() => ProfileTransfer.Copy(source, destination, ["a", "z"], overwrite: true));
            Assert.Equal(names, destination.ListProfiles());
            if (names.Length > 0)
                Assert.Empty(destination.Load("a"));
        }
    }

    public void Dispose() => _root.Delete(true);
}
