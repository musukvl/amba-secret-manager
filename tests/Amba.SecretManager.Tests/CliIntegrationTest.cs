using Amba.SecretManager.SecretStorage;
using Spectre.Console.Testing;

namespace Amba.SecretManager.Tests;

public sealed class DirectoryCliIntegrationTest() : CliIntegrationTest(path => new DirectoryProfileStorage(path));

public sealed class MemoryCliIntegrationTest() : CliIntegrationTest(_ => new MemoryProfileStorage());

public abstract class CliIntegrationTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaCli_");
    private readonly DirectoryInfo _project;
    private readonly IProfileStorage _storage;

    protected CliIntegrationTest(Func<string, IProfileStorage> createStorage)
    {
        _project = _root.CreateSubdirectory("myapp");
        _storage = createStorage(Path.Combine(_root.FullName, ".secret-profiles"));
    }

    [Fact]
    public void Help_ShowsInstalledCommandName()
    {
        Assert.Contains("amba-sm ", RunSuccessfully(_project, "--help"));
        Assert.Contains("amba-sm save", RunSuccessfully(_project, "save", "--help"));
        Assert.Contains("amba-sm tree", RunSuccessfully(_project, "tree", "--help"));
        Assert.NotEqual(0, Invoke(_project, "show").ExitCode);
        Assert.NotEqual(0, Invoke(_project, "list").ExitCode);
    }

    [Fact]
    public void Tree_ListsSavedPathsAndByteCountsWithoutRestoringOrPrintingSecrets()
    {
        var env = Path.Combine(_project.FullName, ".env");
        var folder = _project.CreateSubdirectory(Path.Combine("api", ".secrets"));
        var key = Path.Combine(folder.FullName, "[key].bin");
        File.WriteAllBytes(key, [0, 1, 255]);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(key, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        File.WriteAllText(env, "SECRET=hidden");
        RunSuccessfully(_project, "save", "myapp");
        File.Delete(key);
        File.WriteAllText(env, "LOCAL");

        var output = RunSuccessfully(_project, "tree");

        Assert.Equal(output, RunSuccessfully(_root.CreateSubdirectory("other"), "tree", "myapp"));
        Assert.Contains(".env", output);
        Assert.Contains("api/", output);
        Assert.Contains(".secrets/", output);
        Assert.Contains("[key].bin", output);
        Assert.Contains("2 files", output);
        Assert.Contains("16 bytes", output);
        Assert.DoesNotContain("hidden", output);
        Assert.DoesNotContain(".amba-sm-", output);
        Assert.False(File.Exists(key));
        Assert.Equal("LOCAL", File.ReadAllText(env));
    }

    [Fact]
    public void Tree_DistinguishesEmptyAndMissingProfiles()
    {
        Assert.Equal((1, "Profile not found"), Invoke(_project, "tree", "empty"));
        RunSuccessfully(_project, "save", "empty", "--force");
        var output = RunSuccessfully(_project, "tree", "empty");
        Assert.Contains("empty", output);
        Assert.Contains("0 files", output);
        Assert.Contains("0 bytes", output);
    }

    [Fact]
    public void SaveAndLoad_ExplicitProfileRestoresSecretsAfterCleanCheckout()
    {
        var backend = _project.CreateSubdirectory("backend");
        var nested = backend.CreateSubdirectory(Path.Combine(".secrets", "keys"));
        File.WriteAllText(Path.Combine(_project.FullName, ".env"), "APP=demo");
        File.WriteAllText(Path.Combine(backend.FullName, "local.env"), "PORT=8080");
        File.WriteAllBytes(Path.Combine(nested.FullName, "key.bin"), [0, 1, 255]);
        File.WriteAllText(Path.Combine(_project.FullName, "README.md"), "original");

        var saved = RunSuccessfully(_project, "save", "myapp");
        Assert.Contains("myapp", saved);
        Assert.DoesNotContain("APP=demo", saved);
        Assert.Equal("myapp", RunSuccessfully(_project, "ls"));

        var checkout = _root.CreateSubdirectory(Path.Combine("clone", "different-name"));
        File.WriteAllText(Path.Combine(checkout.FullName, "README.md"), "new checkout");
        var loaded = RunSuccessfully(checkout, "load", "myapp");

        Assert.Contains("myapp", loaded);
        Assert.DoesNotContain("APP=demo", loaded);
        Assert.Equal("APP=demo", File.ReadAllText(Path.Combine(checkout.FullName, ".env")));
        Assert.Equal("PORT=8080", File.ReadAllText(Path.Combine(checkout.FullName, "backend", "local.env")));
        Assert.Equal(new byte[] { 0, 1, 255 }, File.ReadAllBytes(Path.Combine(checkout.FullName, "backend", ".secrets", "keys", "key.bin")));
        Assert.Equal("new checkout", File.ReadAllText(Path.Combine(checkout.FullName, "README.md")));
    }

    [Fact]
    public void Load_NamedProfilesSwitchEnvironmentsAcrossDirectories()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "MODE=prod");
        RunSuccessfully(_project, "save", "production");
        File.WriteAllText(env, "MODE=dev");
        RunSuccessfully(_project, "save", "development");

        var other = _root.CreateSubdirectory("other");
        var destination = Path.Combine(other.FullName, ".env");
        var profiles = RunSuccessfully(other, "ls").Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal(["development", "production"], profiles);

        RunSuccessfully(other, "load", "development");
        Assert.Equal("MODE=dev", File.ReadAllText(destination));
        RunSuccessfully(other, "load", "production");
        Assert.Equal("MODE=prod", File.ReadAllText(destination));
        Assert.Equal("MODE=dev", File.ReadAllText(env));
    }

    [Fact]
    public void Save_ReplacingOneProfileRemovesStaleSecretsAndPreservesOtherProfiles()
    {
        var obsolete = Path.Combine(_project.FullName, "old.env");
        File.WriteAllText(obsolete, "OLD=1");
        RunSuccessfully(_project, "save", "backup");
        RunSuccessfully(_project, "save", "current");

        File.Delete(obsolete);
        File.WriteAllText(Path.Combine(_project.FullName, "new.env"), "NEW=1");
        RunSuccessfully(_project, "save", "current");

        var checkout = _root.CreateSubdirectory("checkout");
        RunSuccessfully(checkout, "load", "current");
        Assert.False(File.Exists(Path.Combine(checkout.FullName, "old.env")));
        Assert.Equal("NEW=1", File.ReadAllText(Path.Combine(checkout.FullName, "new.env")));

        RunSuccessfully(checkout, "load", "backup");
        Assert.Equal("OLD=1", File.ReadAllText(Path.Combine(checkout.FullName, "old.env")));
    }

    [Fact]
    public void List_BeforeFirstSaveReportsNoProfiles()
    {
        Assert.Equal("No profiles saved.", RunSuccessfully(_project, "ls"));
    }

    [Fact]
    public void Load_MissingProfileReturnsErrorAndLeavesLocalSecretsUntouched()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "MODE=original");
        RunSuccessfully(_project, "save", "myapp");
        File.WriteAllText(env, "MODE=local");

        var (exitCode, output) = Invoke(_project, "load", "missing");

        Assert.Equal(1, exitCode);
        Assert.Equal("Profile not found", output);
        Assert.Equal("MODE=local", File.ReadAllText(env));
        Assert.Equal("myapp", RunSuccessfully(_project, "ls"));
    }

    [Fact]
    public void InvalidProfileNames_AreRejectedBeforeChangingExistingProfiles()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "ORIGINAL=1");
        RunSuccessfully(_project, "save", "myapp");
        File.WriteAllText(env, "LOCAL=1");

        string[] names = ["", " ", ".", "..", "test.", "test ", "sub/dir", @"sub\dir",
            "C:profile", "NUL.txt", "com1", "one*two", Path.Combine(_root.FullName, "absolute")];
        foreach (var name in names)
        {
            foreach (var command in new[] { "save", "load", "tree" })
            {
                var (exitCode, output) = Invoke(_project, command, name);
                Assert.NotEqual(0, exitCode);
                Assert.Contains("Invalid profile name", output);
            }
        }

        Assert.Equal("LOCAL=1", File.ReadAllText(env));
        Assert.Equal("ORIGINAL=1", ReadSavedEnv("myapp"));
        Assert.Equal("myapp", RunSuccessfully(_project, "ls"));
    }

    [Fact]
    public void EmptySave_RequiresForceAndKeepsExistingProfileOnFailure()
    {
        var env = Path.Combine(_project.FullName, ".env");
        var first = Invoke(_project, "save", "prod");
        Assert.NotEqual(0, first.ExitCode);
        Assert.Equal("No profiles saved.", RunSuccessfully(_project, "ls"));
        File.WriteAllText(env, "ORIGINAL=1");
        RunSuccessfully(_project, "save", "prod");
        File.Delete(env);

        var failed = Invoke(_project, "save", "prod");
        Assert.NotEqual(0, failed.ExitCode);
        Assert.Contains("--force", failed.Output);
        Assert.Equal("ORIGINAL=1", ReadSavedEnv("prod"));

        RunSuccessfully(_project, "save", "prod", "--force");
        Assert.Equal("prod", RunSuccessfully(_project, "ls"));
        Assert.Empty(_storage.Load("prod"));
    }

    [Theory]
    [InlineData("save")]
    [InlineData("load")]
    [InlineData("tree")]
    [InlineData("ls")]
    public void UnexpectedArgumentsAfterSeparator_CannotSelectProfile(string command)
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "ORIGINAL=1");
        RunSuccessfully(_project, "save", "myapp");
        File.WriteAllText(env, "LOCAL=1");

        var (exitCode, output) = Invoke(_project, command, "--", "prod");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("--", output);
        Assert.Equal("LOCAL=1", File.ReadAllText(env));
        Assert.Equal("ORIGINAL=1", ReadSavedEnv("myapp"));
        Assert.Equal("myapp", RunSuccessfully(_project, "ls"));
    }

    [Fact]
    public void UnknownSaveOption_DoesNotCreateProfile()
    {
        var (exitCode, _) = Invoke(_project, "save", "--typo");
        Assert.NotEqual(0, exitCode);
        Assert.Empty(_storage.ListProfiles());
    }

    [Fact]
    public void ProfileNameWithSpacesAndBrackets_IsDisplayedLiterally()
    {
        const string profile = "demo [test]";
        File.WriteAllText(Path.Combine(_project.FullName, ".env"), "DEMO=ok");
        Assert.Contains(profile, RunSuccessfully(_project, "save", profile));
        Assert.Equal(profile, RunSuccessfully(_project, "ls"));
        Assert.Contains(profile, RunSuccessfully(_project, "load", profile));
    }

    [Fact]
    public void UnknownCommand_ReturnsErrorWithoutCreatingProfiles()
    {
        var (exitCode, output) = Invoke(_project, "savve");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("savve", output);
        Assert.Empty(_storage.ListProfiles());
    }

    [Fact]
    public void MissingProfileOrProfileOption_CannotUseTheWorkingDirectoryAsDefault()
    {
        var file = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(file, "KEY=stored");
        RunSuccessfully(_project, "save", "myapp");
        File.WriteAllText(file, "KEY=local");
        foreach (var command in new[] { "save", "load", "diff", "create", "get", "set" })
        {
            Assert.NotEqual(0, Invoke(_project, command).ExitCode);
            Assert.NotEqual(0, Invoke(_project, command, "--profile", "myapp").ExitCode);
        }
        Assert.NotEqual(0, Invoke(_project, "save", "--force").ExitCode);
        Assert.Equal("KEY=stored", ReadSavedEnv("myapp"));
        Assert.Equal("KEY=local", File.ReadAllText(file));
    }

    [Fact]
    public void CreateAndInteractiveSet_IgnoreLocalSecretsAndMaskInput()
    {
        File.WriteAllText(Path.Combine(_project.FullName, ".env"), "LOCAL=hidden");
        RunSuccessfully(_project, "create", "demo");
        Assert.Empty(_storage.Load("demo"));
        using var console = new TestConsole().Interactive();
        console.Input.PushTextWithEnter("test-private-token");
        var code = Program.Run(["set", "demo/api/.env:KEY"], _project, new StorageConfiguration(_root.FullName), console, _storage);
        Assert.Equal(0, code);
        Assert.DoesNotContain("test-private-token", console.Output);
        Assert.Equal("test-private-token", RunSuccessfully(_project, "get", "demo/api/.env:KEY"));
        Assert.Equal("api/", RunSuccessfully(_project, "ls", "demo"));
        Assert.False(Directory.Exists(Path.Combine(_project.FullName, "api")));
    }

    [Fact]
    public void BadAddresses_CannotCreateProfilesOrEscapeTheStore()
    {
        string[] invalid = ["KEY", ".env:KEY", "/demo/.env:KEY", "demo/.env", "demo/.env:", "demo/.env:A=B",
            "demo/.env:BAD KEY", "demo/../.env:KEY", "demo/./.env:KEY", "demo//.env:KEY", "../.env:KEY",
            "demo/.secrets/cert.pem:KEY", @"demo/..\.env:KEY", "demo/file.env:KEY:OTHER", "demo/C:/file.env:KEY"];
        foreach (var address in invalid)
        {
            Assert.NotEqual(0, Invoke(_project, "get", address).ExitCode);
            Assert.NotEqual(0, Invoke(_project, "set", address).ExitCode);
        }
        Assert.Empty(_storage.ListProfiles());
    }

    [Fact]
    public void Diff_PreviewsFileChangesAndEmptySaveWithoutRevealingValues()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "KEY=private\n");
        var secrets = _project.CreateSubdirectory(".secrets");
        var binary = Path.Combine(secrets.FullName, "key.bin");
        File.WriteAllBytes(binary, [0, 1, 2]);
        var added = RunSuccessfully(_project, "diff", "new");
        Assert.Contains("+ .env", added);
        Assert.Contains("+ .secrets/key.bin", added);
        Assert.Empty(_storage.ListProfiles());
        RunSuccessfully(_project, "save", "new");
        File.WriteAllText(env, "# private comment\nKEY=private\n");
        File.WriteAllBytes(binary, [0, 1, 3]);
        var updated = RunSuccessfully(_project, "diff", "new");
        Assert.Contains("~ .env", updated);
        Assert.Contains("~ .secrets/key.bin", updated);
        Assert.DoesNotContain("private", updated);
        Assert.DoesNotContain("~ KEY", updated);
        File.WriteAllText(env, "KEY=\"private");
        var invalid = RunSuccessfully(_project, "diff", "new");
        Assert.Contains("~ .env", invalid);
        Assert.DoesNotContain("private", invalid);
        File.Delete(env);
        File.Delete(binary);
        var removed = RunSuccessfully(_project, "diff", "new");
        Assert.Contains("- .env", removed);
        Assert.Contains("- .secrets/key.bin", removed);
        Assert.Contains("--force", removed);
        Assert.NotEqual(0, Invoke(_project, "save", "new").ExitCode);
        Assert.Equal("private", RunSuccessfully(_project, "get", "new/.env:KEY"));
        Assert.False(File.Exists(env));
    }

    [Fact]
    public void Diff_TracksOwnerExecuteChanges()
    {
        if (OperatingSystem.IsWindows())
            return;

        var file = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(file, "KEY=unchanged");
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        RunSuccessfully(_project, "save", "env");
        File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserExecute);
        Assert.Contains("~ .env", RunSuccessfully(_project, "diff", "env"));
    }

    private string ReadSavedEnv(string profile)
    {
        var file = Assert.Single(_storage.Load(profile));
        Assert.Equal(".env", file.RelativePath);
        using var reader = new StreamReader(file.OpenRead());
        return reader.ReadToEnd();
    }

    private string RunSuccessfully(DirectoryInfo directory, params string[] args)
    {
        var (exitCode, output) = Invoke(directory, args);
        Assert.True(exitCode == 0, output);
        return output;
    }

    private (int ExitCode, string Output) Invoke(DirectoryInfo directory, params string[] args)
    {
        using var console = new TestConsole();
        var exitCode = Program.Run(args, directory, new StorageConfiguration(_root.FullName), console, _storage);
        return (exitCode, console.Output.Trim());
    }

    public void Dispose() => _root.Delete(true);
}
