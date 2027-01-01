using Amba.SecretManager.SecretStorage;
using Spectre.Console.Testing;

namespace Amba.SecretManager.Tests;

public class HomeDirectoryTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaHome_");
    private readonly DirectoryInfo _project;

    public HomeDirectoryTest()
    {
        _project = _root.CreateSubdirectory($"project-{Guid.NewGuid():N}");
        File.WriteAllText(Path.Combine(_project.FullName, ".env"), "DEMO=value");
    }

    [Fact]
    public void DefaultStorage_UsesTheSystemUserProfile()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(Path.Combine(home, ".amba-secret-manager", "profiles"), new StorageConfiguration(null).ProfilesPath);
    }

    [Fact]
    public async Task ConfiguredHome_OverridesUserProfileForAllCommands()
    {
        var home = _root.CreateSubdirectory("Профили тест").FullName;
        var env = Path.Combine(_project.FullName, ".env");

        var saved = await Run("save", home);
        Assert.True(saved.ExitCode == 0, saved.Output);
        Assert.Equal("DEMO=value", File.ReadAllText(Path.Combine(home, ".amba-secret-manager", "profiles", "explicit-profile", ".env")));
        Assert.False(Directory.Exists(Path.Combine(_root.FullName, ".amba-secret-manager", "profiles")));

        var listed = await Run("ls", home);
        Assert.Equal(0, listed.ExitCode);
        Assert.Equal("explicit-profile", listed.Output.Trim());

        File.Delete(env);
        var shown = await Run("tree", home);
        Assert.Equal(0, shown.ExitCode);
        Assert.Contains(".env", shown.Output);
        Assert.False(File.Exists(env));

        var loaded = await Run("load", home);
        Assert.True(loaded.ExitCode == 0, loaded.Output);
        Assert.Equal("DEMO=value", File.ReadAllText(env));
    }

    [Fact]
    public async Task UnixHome_UsesSystemProfileAndRejectsMissingDirectory()
    {
        if (OperatingSystem.IsWindows())
            return;

        var saved = await Run("save", null);
        Assert.True(saved.ExitCode == 0, saved.Output);
        Assert.True(File.Exists(Path.Combine(_root.FullName, ".amba-secret-manager", "profiles", "explicit-profile", ".env")));

        var failed = await Run("save", null, Path.Combine(_root.FullName, "missing"));
        Assert.NotEqual(0, failed.ExitCode);
        Assert.Contains("AMBA_SM_HOME", failed.Output);
        Assert.False(Directory.Exists(Path.Combine(_project.FullName, ".amba-secret-manager", "profiles")));
    }

    [Fact]
    public async Task InvalidOverride_DoesNotFallBackToUserProfileOrWorkingDirectory()
    {
        Assert.Throws<InvalidOperationException>(() => new StorageConfiguration(Path.GetPathRoot(_root.FullName)));
        foreach (var home in new[] { "relative", Path.Combine(_root.FullName, "missing") })
        {
            var result = await Run("save", home);
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("AMBA_SM_HOME", result.Output);
        }

        Assert.Empty(_root.GetDirectories(".amba-secret-manager", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("typo", "SM_PROVIDER")]
    [InlineData("sqlcipher", "SM_PASSWORD")]
    public async Task InvalidProviderOrMissingPassword_NeverSavesPlaintext(string provider, string error)
    {
        var result = await Run("save", _root.FullName, provider: provider);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(error, result.Output);
        Assert.False(Directory.Exists(Path.Combine(_root.FullName, ".amba-secret-manager", "profiles")));
        Assert.False(File.Exists(Path.Combine(_root.FullName, ".amba-secret-manager", "profiles.db")));
    }

    [Fact]
    public void InteractiveInit_SavesTheSelectedProvider()
    {
        using var console = new TestConsole().Interactive();
        console.Input.PushTextWithEnter("sqlcipher");
        var configuration = new StorageConfiguration(_root.FullName);
        Assert.Equal(0, Program.Run(["init"], _project, configuration, console));
        Assert.Equal("sqlcipher", configuration.ReadProvider());
        Assert.Contains("SM_PASSWORD", console.Output);
    }

    private static string ConfigDirectory(string home) => OperatingSystem.IsLinux()
        ? Path.Combine(home, ".config", "amba-secret-manager")
        : Path.Combine(home, ".amba-secret-manager");

    [Fact]
    public async Task InitAndConfig_PreservePrivatePasswordWithoutPrintingItOrPersistingOverrides()
    {
        var home = _root.CreateSubdirectory("home").FullName;
        var root = ConfigDirectory(home);
        var config = Path.Combine(root, ".config");
        Assert.Equal("directory", (await Run("config", home, args: ["storage.provider"])).Output.Trim());
        Assert.False(Directory.Exists(root));

        var init = await Run("init", home, args: ["--provider", "SQLCipher"], password: "do-not-store");
        Assert.True(init.ExitCode == 0, init.Output);
        Assert.DoesNotContain("do-not-store", init.Output);
        Assert.Equal(config, Assert.Single(Directory.GetFileSystemEntries(root)));
        var contents = File.ReadAllText(config);
        Assert.DoesNotContain("do-not-store", contents);
        var password = File.ReadAllLines(config).Single(line => line.Contains("password = ")).Split(" = ")[1];
        Assert.Equal(32, Convert.FromBase64String(password).Length);
        Assert.DoesNotContain(password, init.Output);
        if (!OperatingSystem.IsWindows())
        {
            var owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(owner, File.GetUnixFileMode(config));
            Assert.Equal(owner | UnixFileMode.UserExecute, File.GetUnixFileMode(root));
        }

        Assert.Equal(0, (await Run("init", home)).ExitCode);
        Assert.Equal(contents, File.ReadAllText(config));
        Assert.Equal("storage.provider=sqlcipher", (await Run("config", home, args: ["--list"])).Output.Trim());
        Assert.Equal("sqlcipher", (await Run("config", home, provider: "directory", args: ["storage.provider"])).Output.Trim());
        var query = await Run("config", home, args: ["sqlcipher.password"]);
        Assert.NotEqual(0, query.ExitCode);
        Assert.DoesNotContain(password, query.Output);
        Assert.Equal(0, (await Run("config", home, args: ["storage.provider", "directory"])).ExitCode);
        Assert.Equal("storage.provider=directory", (await Run("config", home)).Output.Trim());
        Assert.Equal(0, (await Run("save", home)).ExitCode);
        Assert.Equal(0, (await Run("config", home, args: ["storage.provider", "sqlcipher"])).ExitCode);
        Assert.Equal(contents, File.ReadAllText(config));
        Assert.False(Directory.Exists(ConfigDirectory(_root.FullName)));
    }

    [SqlCipherFact]
    public async Task GeneratedPassword_WorksAcrossCommandsAndSurvivesWrongOverride()
    {
        var home = _root.FullName;
        var config = Path.Combine(ConfigDirectory(home), ".config");
        Assert.Equal(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
        var original = File.ReadAllText(config);
        var saved = await Run("save", home);
        Assert.True(saved.ExitCode == 0, saved.Output);
        Assert.True(File.Exists(Path.Combine(home, ".amba-secret-manager", "profiles.db")));
        File.Delete(Path.Combine(_project.FullName, ".env"));

        var wrong = await Run("ls", home, password: "wrong-key");
        Assert.NotEqual(0, wrong.ExitCode);
        Assert.DoesNotContain("wrong-key", wrong.Output);
        Assert.Equal(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
        Assert.Equal(original, File.ReadAllText(config));
        Assert.Contains(".env", (await Run("tree", home)).Output);
        Assert.Equal(0, (await Run("init", home, args: ["--provider", "directory"])).ExitCode);
        Assert.Equal(0, (await Run("load", home, args: ["--provider", "sqlcipher"])).ExitCode);
        Assert.Equal("DEMO=value", File.ReadAllText(Path.Combine(_project.FullName, ".env")));
    }

    [SqlCipherFact]
    public async Task ExistingDatabase_UsesOriginalOverrideAndNeverGeneratesAReplacementPassword()
    {
        var home = _root.FullName;
        const string password = "test-only 'pass;word";
        Assert.Equal(0, (await Run("save", home, provider: "sqlcipher", password: password)).ExitCode);
        var init = await Run("init", home, args: ["--provider", "sqlcipher"], password: password);
        Assert.Equal(0, init.ExitCode);
        Assert.Contains("Existing database", init.Output);
        var config = Path.Combine(ConfigDirectory(home), ".config");
        Assert.Equal(["[storage]", "    provider = sqlcipher"], File.ReadAllLines(config));
        Assert.NotEqual(0, (await Run("ls", home)).ExitCode);
        Assert.Equal("explicit-profile", (await Run("ls", home, password: password)).Output.Trim());
    }

    [Fact]
    public async Task LinuxInit_ReadsPreviousDefaultAndSeparatesConfigurationFromData()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var home = _root.FullName;
        var data = _root.CreateSubdirectory(".amba-secret-manager");
        var previous = Path.Combine(data.FullName, ".config");
        File.WriteAllText(previous, "[storage]\nprovider = sqlcipher");
        var shared = _root.CreateSubdirectory(".config");
        var mode = File.GetUnixFileMode(shared.FullName);
        Assert.Equal("sqlcipher", (await Run("config", home, args: ["storage.provider"])).Output.Trim());
        Assert.Equal(0, (await Run("init", home)).ExitCode);
        Assert.Contains("password = ", File.ReadAllText(Path.Combine(ConfigDirectory(home), ".config")));
        Assert.DoesNotContain("password", File.ReadAllText(previous));
        Assert.Equal(mode, File.GetUnixFileMode(shared.FullName));
    }

    [Fact]
    public async Task CommandProvider_OverridesEnvironmentAndConfigForOneInvocation()
    {
        var home = _root.FullName;
        Assert.Equal(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
        Assert.Equal(0, (await Run("save", home, provider: "directory")).ExitCode);
        var file = Path.Combine(_project.FullName, ".env");
        File.Delete(file);
        foreach (var command in new[] { "ls", "tree", "load", "save" })
        {
            var result = await Run(command, home, provider: "sqlcipher", args: ["--provider", "directory"]);
            Assert.True(result.ExitCode == 0, result.Output);
        }
        Assert.Equal("DEMO=value", File.ReadAllText(file));
        Assert.Contains("No profiles saved", (await Run("ls", home)).Output);
        Assert.Contains("No profiles saved", (await Run("ls", home, provider: "directory", args: ["--provider", "sqlcipher"])).Output);
    }

    [Fact]
    public async Task InvalidSettings_DoNotChangeDefaultsOrSavePlaintext()
    {
        var home = _root.FullName;
        var root = ConfigDirectory(home);
        Assert.Equal(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
        Assert.NotEqual(0, (await Run("init", home, args: ["--provider", "typo"])).ExitCode);
        Assert.NotEqual(0, (await Run("config", home, args: ["storage.provider", "typo"])).ExitCode);
        Assert.NotEqual(0, (await Run("config", home, args: ["password", "directory"])).ExitCode);
        Assert.NotEqual(0, (await Run("save", home, provider: "directory", args: ["--provider", "typo"])).ExitCode);
        Assert.Equal("sqlcipher", (await Run("config", home, args: ["storage.provider"])).Output.Trim());

        var config = Path.Combine(root, ".config");
        foreach (var invalid in new[] { "", "[storage]\nprovider = unknown", "[other]\nprovider = directory" })
        {
            File.WriteAllText(config, invalid);
            Assert.NotEqual(0, (await Run("save", home)).ExitCode);
            Assert.NotEqual(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
            Assert.Equal(invalid, File.ReadAllText(config));
        }

        Assert.Equal(config, Assert.Single(Directory.GetFileSystemEntries(root)));
    }

    [Fact]
    public async Task LinkedRootOrConfig_CannotRedirectConfigurationOrSaves()
    {
        if (OperatingSystem.IsWindows())
            return;

        var home = _root.FullName;
        var root = Path.Combine(home, ".amba-secret-manager");
        Directory.CreateSymbolicLink(root, _project.FullName);
        Assert.NotEqual(0, (await Run("init", home, args: ["--provider", "directory"])).ExitCode);
        Assert.NotEqual(0, (await Run("save", home, args: ["--provider", "directory"])).ExitCode);
        Directory.Delete(root);

        if (OperatingSystem.IsLinux())
        {
            var shared = Path.Combine(home, ".config");
            Directory.CreateSymbolicLink(shared, _project.FullName);
            Assert.NotEqual(0, (await Run("init", home, args: ["--provider", "sqlcipher"])).ExitCode);
            Assert.False(Directory.Exists(Path.Combine(_project.FullName, "amba-secret-manager")));
            Directory.Delete(shared);
        }

        Directory.CreateDirectory(ConfigDirectory(home));
        var target = Path.Combine(_project.FullName, "config");
        File.WriteAllText(target, "[storage]\nprovider = directory");
        File.CreateSymbolicLink(Path.Combine(ConfigDirectory(home), ".config"), target);
        Assert.NotEqual(0, (await Run("config", home, args: ["storage.provider", "sqlcipher"])).ExitCode);
        Assert.NotEqual(0, (await Run("save", home)).ExitCode);
        Assert.Equal("[storage]\nprovider = directory", File.ReadAllText(target));
        Assert.False(Directory.Exists(Path.Combine(root, "profiles")));
    }

    [Theory]
    [InlineData("directory", ".secret-profiles")]
    [InlineData("sqlcipher", ".secret-profiles.db")]
    public async Task LegacyStorage_IsReportedBeforeCreatingAnotherStore(string provider, string name)
    {
        var legacy = Path.Combine(_root.FullName, name);
        if (provider == "directory")
            Directory.CreateDirectory(legacy);
        else
            File.WriteAllText(legacy, "legacy");

        var result = await Run("save", _root.FullName, provider: provider);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("legacy storage", result.Output);
        Assert.True(Path.Exists(legacy));
        Assert.False(Directory.Exists(Path.Combine(_root.FullName, ".amba-secret-manager")));
    }

    private Task<(int ExitCode, string Output)> Run(string command, string? configuredHome, string? home = null,
        string? provider = null, string[]? args = null, string? password = null) =>
        CliProcess.Run(_project, command, configuredHome, home ?? _root.FullName, provider,
            command is "save" or "load" ? ["explicit-profile", .. args ?? []] : args, password);

    public void Dispose() => _root.Delete(true);
}
