using Amba.SecretManager;
using Amba.SecretManager.SecretStorage;
using Spectre.Console.Testing;

namespace Amba.SecretManagerTest;

public class CliIntegrationTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaCli_");
    private readonly DirectoryInfo _project;
    private readonly string _profiles;

    public CliIntegrationTest()
    {
        _project = _root.CreateSubdirectory("myapp");
        _profiles = Path.Combine(_root.FullName, ".secret-profiles");
    }

    [Fact]
    public void SaveAndLoad_UseDirectoryNameAndRestoreSecretsAfterCleanCheckout()
    {
        var backend = _project.CreateSubdirectory("backend");
        var nested = backend.CreateSubdirectory(Path.Combine(".secrets", "keys"));
        File.WriteAllText(Path.Combine(_project.FullName, ".env"), "APP=demo");
        File.WriteAllText(Path.Combine(backend.FullName, "local.env"), "PORT=8080");
        File.WriteAllBytes(Path.Combine(nested.FullName, "key.bin"), [0, 1, 255]);
        File.WriteAllText(Path.Combine(_project.FullName, "README.md"), "original");

        var saved = RunSuccessfully(_project, "save");
        Assert.Contains("myapp", saved);
        Assert.DoesNotContain("APP=demo", saved);
        Assert.Equal("myapp", RunSuccessfully(_project, "list"));

        var checkout = _root.CreateSubdirectory(Path.Combine("clone", "myapp"));
        File.WriteAllText(Path.Combine(checkout.FullName, "README.md"), "new checkout");
        var loaded = RunSuccessfully(checkout, "load");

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
        var profiles = RunSuccessfully(other, "list").Split('\n', StringSplitOptions.TrimEntries);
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
        Assert.Equal("No profiles saved.", RunSuccessfully(_project, "list"));
    }

    [Fact]
    public void Load_MissingProfileReturnsErrorAndLeavesLocalSecretsUntouched()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "MODE=original");
        RunSuccessfully(_project, "save");
        File.WriteAllText(env, "MODE=local");

        var (exitCode, output) = Invoke(_project, "load", "missing");

        Assert.Equal(1, exitCode);
        Assert.Equal("Profile not found", output);
        Assert.Equal("MODE=local", File.ReadAllText(env));
        Assert.Equal("myapp", RunSuccessfully(_project, "list"));
    }

    [Fact]
    public void InvalidProfileNames_AreRejectedBeforeChangingExistingProfiles()
    {
        var env = Path.Combine(_project.FullName, ".env");
        File.WriteAllText(env, "ORIGINAL=1");
        RunSuccessfully(_project, "save");
        File.WriteAllText(env, "LOCAL=1");

        string[] names = ["", " ", ".", "..", "test.", "test ", "sub/dir", @"sub\dir",
            "C:profile", "NUL.txt", "com1", "one*two", Path.Combine(_root.FullName, "absolute")];
        foreach (var name in names)
        {
            foreach (var command in new[] { "save", "load" })
            {
                var (exitCode, output) = Invoke(_project, command, name);
                Assert.NotEqual(0, exitCode);
                Assert.Contains("Invalid profile name", output);
            }
        }

        Assert.Equal("LOCAL=1", File.ReadAllText(env));
        Assert.Equal("ORIGINAL=1", File.ReadAllText(Path.Combine(_profiles, "myapp", ".env")));
        Assert.Equal("myapp", RunSuccessfully(_project, "list"));
    }

    [Fact]
    public void UnknownSaveOption_DoesNotReplaceDefaultProfile()
    {
        var (exitCode, _) = Invoke(_project, "save", "--typo");
        Assert.NotEqual(0, exitCode);
        Assert.False(Directory.Exists(_profiles));
    }

    [Fact]
    public void ProfileNameWithSpacesAndBrackets_IsDisplayedLiterally()
    {
        const string profile = "demo [test]";
        Assert.Contains(profile, RunSuccessfully(_project, "save", profile));
        Assert.Equal(profile, RunSuccessfully(_project, "list"));
        Assert.Contains(profile, RunSuccessfully(_project, "load", profile));
    }

    [Fact]
    public void UnknownCommand_ReturnsErrorWithoutCreatingProfiles()
    {
        var (exitCode, output) = Invoke(_project, "savve");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("savve", output);
        Assert.False(Directory.Exists(_profiles));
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
        var exitCode = Program.Run(args, directory, new SecretStorageService(_profiles), console);
        return (exitCode, console.Output.Trim());
    }

    public void Dispose() => _root.Delete(true);
}
