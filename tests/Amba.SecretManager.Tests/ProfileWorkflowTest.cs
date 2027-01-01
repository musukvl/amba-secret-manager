using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

public sealed class ProfileWorkflowTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaWorkflow_");
    private readonly DirectoryInfo _home;
    private readonly DirectoryInfo _first;
    private readonly DirectoryInfo _second;

    public ProfileWorkflowTest()
    {
        _home = _root.CreateSubdirectory("home");
        _first = _root.CreateSubdirectory("checkout-a");
        _second = _root.CreateSubdirectory("checkout-b");
    }

    private Task<(int ExitCode, string Output)> Run(DirectoryInfo project, string command, string[] args, string? input = null) =>
        CliProcess.Run(project, command, _home.FullName, _home.FullName, args: args, input: input);

    private async Task<string> Success(DirectoryInfo project, string command, params string[] args)
    {
        var result = await Run(project, command, args);
        Assert.True(result.ExitCode == 0, result.Output);
        if (command != "get")
            Assert.DoesNotContain("private-value", result.Output);
        return result.Output.Trim();
    }

    private async Task Set(string address, string value)
    {
        var result = await Run(_first, "set", [address, "--stdin"], value + "\n");
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.DoesNotContain(value, result.Output);
    }

    [Fact]
    public Task Directory_CreateEditCompareSaveAndRestore() => CheckWorkflow("directory");

    [SqlCipherFact]
    public Task SqlCipher_CreateEditCompareSaveAndRestore() => CheckWorkflow("sqlcipher");

    private async Task CheckWorkflow(string provider)
    {
        const string dev = "logbook-dev";
        const string file = "backend/.env";
        const string key = dev + "/" + file + ":DB_CONNECTION";
        const string stageKey = "logbook-stage/backend/.env:DB_CONNECTION";
        var firstFile = Path.Combine(_first.FullName, file);
        var secondFile = Path.Combine(_second.FullName, file);
        var token = "private-value[red]=" + new string('a', 130);
        await Success(_first, "init", "--provider", provider);
        Assert.Equal("No profiles saved.", await Success(_first, "tree"));
        await Success(_first, "create", dev);
        Assert.Contains("0 files", await Success(_second, "tree", dev));
        Assert.NotEqual(0, (await Run(_first, "create", [dev])).ExitCode);

        await Set(key, "private-value-dev");
        await Set(dev + "/" + file + ":API_TOKEN", token);
        await Set(stageKey, "private-value-stage");
        Assert.NotEqual(0, (await Run(_first, "create", [dev])).ExitCode);
        Assert.Empty(_first.GetFileSystemInfos());
        Assert.Empty(_second.GetFileSystemInfos());
        Assert.Equal(["logbook-dev", "logbook-stage"], (await Success(_second, "ls")).Split(Environment.NewLine));
        Assert.Equal("backend/", await Success(_second, "ls", dev));
        Assert.Equal(".env", await Success(_second, "ls", dev + "/backend/"));
        Assert.Equal(["DB_CONNECTION", "API_TOKEN"], (await Success(_second, "ls", dev + "/" + file)).Split(Environment.NewLine));
        var all = await Success(_second, "tree");
        Assert.Contains("logbook-dev", all);
        Assert.Contains("logbook-stage", all);
        Assert.DoesNotContain("logbook-stage", await Success(_first, "tree", dev));
        Assert.Equal(token, await Success(_second, "get", dev + "/" + file + ":API_TOKEN"));

        await Success(_first, "load", dev);
        Assert.Contains("No changes.", await Success(_first, "diff", dev));
        await Set(key, "private-value-edited");
        Assert.Contains("private-value-dev", File.ReadAllText(firstFile));
        Assert.Contains("~ DB_CONNECTION", await Success(_first, "diff", dev));
        await Success(_first, "load", dev);
        Assert.Contains("private-value-edited", File.ReadAllText(firstFile));

        File.WriteAllText(firstFile, "DB_CONNECTION=private-value-local\nNEW_KEY=private-value-new\n");
        var nested = _first.CreateSubdirectory(Path.Combine("backend", ".secrets"));
        File.WriteAllBytes(Path.Combine(nested.FullName, "key.bin"), [0, 1, 255]);
        var preview = await Success(_first, "diff", dev);
        Assert.Contains("~ backend/.env", preview);
        Assert.Contains("~ DB_CONNECTION", preview);
        Assert.Contains("+ NEW_KEY", preview);
        Assert.Contains("- API_TOKEN", preview);
        Assert.Contains("+ backend/.secrets/key.bin", preview);
        Assert.Equal("private-value-edited", await Success(_first, "get", key));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(firstFile, File.GetUnixFileMode(firstFile) | UnixFileMode.UserExecute);
        await Success(_first, "save", dev);
        Assert.Contains("No changes.", await Success(_first, "diff", dev));
        await Set(dev + "/.env:ROOT", "private-value-root");
        await Set(key, "private-value-final");
        var backup = await Success(_first, "backup");
        var snapshot = new StorageConfiguration(backup.Split(Environment.NewLine).Last());
        Assert.False(File.Exists(snapshot.ConfigPath));
        await Success(_second, "load", dev);
        Assert.Equal("DB_CONNECTION=private-value-final\nNEW_KEY=private-value-new\n", File.ReadAllText(secondFile));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(secondFile).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(new byte[] { 0, 1, 255 }, File.ReadAllBytes(Path.Combine(_second.FullName, "backend", ".secrets", "key.bin")));
        Assert.Equal("private-value-stage", await Success(_first, "get", stageKey));
        Assert.Equal(provider, await Success(_first, "config", "storage.provider"));
    }

    [Fact]
    public async Task Set_RejectsMissingInputExtraArgumentsAndPathConflictsWithoutEchoingValues()
    {
        await Set("demo/folder.env/.env:TOKEN", "private-value-original");
        foreach (var address in new[] { "demo/folder.env:KEY", "demo/folder.env/.env/nested.env:KEY" })
            Assert.NotEqual(0, (await Run(_first, "set", [address, "--stdin"], "bad")).ExitCode);

        const string key = "demo/folder.env/.env:TOKEN";
        var extra = await Run(_first, "set", [key, "private-value-argument"]);
        Assert.NotEqual(0, extra.ExitCode);
        Assert.DoesNotContain("private-value", extra.Output);
        Assert.NotEqual(0, (await Run(_first, "set", [key, "--stdin"])).ExitCode);
        Assert.NotEqual(0, (await Run(_first, "set", [key, "--stdin"], "one\ntwo\n")).ExitCode);
        Assert.Equal("private-value-original", await Success(_first, "get", key));
        Assert.NotEqual(0, (await Run(_first, "get", ["demo/folder.env/.env:MISSING"])).ExitCode);
        var empty = await Run(_first, "set", [key, "--stdin"], "\n");
        Assert.Equal(0, empty.ExitCode);
        Assert.Equal("", await Success(_second, "get", key));
    }

    [SqlCipherFact]
    public async Task ProviderOverride_IsolatesEditsAndDiffWithoutSwitchingDefaults()
    {
        await Success(_first, "init", "--provider", "sqlcipher");
        await Set("demo/.env:KEY", "private-value-sql");
        await Success(_first, "create", "demo", "--provider", "directory");
        var result = await Run(_first, "set", ["demo/.env:KEY", "--provider", "directory", "--stdin"], "private-value-dir");
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal("private-value-dir", await Success(_second, "get", "demo/.env:KEY", "--provider", "directory"));
        Assert.Equal("private-value-sql", await Success(_second, "get", "demo/.env:KEY"));
        await Success(_second, "load", "demo");
        Assert.Contains("~ KEY", await Success(_second, "diff", "demo", "--provider", "directory"));
        Assert.Contains("No changes.", await Success(_second, "diff", "demo"));
        Assert.Equal("sqlcipher", await Success(_first, "config", "storage.provider"));
    }

    public void Dispose() => _root.Delete(true);
}
