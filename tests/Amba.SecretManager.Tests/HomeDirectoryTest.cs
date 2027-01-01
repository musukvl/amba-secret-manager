using System.Diagnostics;
using Amba.SecretManager.SecretStorage;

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
        Assert.Equal(Path.Combine(home, ".secret-profiles"), DirectoryProfileStorage.GetStorageRoot(null));
    }

    [Fact]
    public async Task ConfiguredHome_OverridesUserProfileForAllCommands()
    {
        var home = _root.CreateSubdirectory("Профили тест").FullName;
        var env = Path.Combine(_project.FullName, ".env");

        var saved = await Run("save", home);
        Assert.True(saved.ExitCode == 0, saved.Output);
        Assert.Equal("DEMO=value", File.ReadAllText(Path.Combine(home, ".secret-profiles", _project.Name, ".env")));
        Assert.False(Directory.Exists(Path.Combine(_root.FullName, ".secret-profiles")));

        var listed = await Run("list", home);
        Assert.Equal(0, listed.ExitCode);
        Assert.Equal(_project.Name, listed.Output.Trim());

        File.Delete(env);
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
        Assert.True(File.Exists(Path.Combine(_root.FullName, ".secret-profiles", _project.Name, ".env")));

        var failed = await Run("save", null, Path.Combine(_root.FullName, "missing"));
        Assert.NotEqual(0, failed.ExitCode);
        Assert.Contains("SM_HOME", failed.Output);
        Assert.False(Directory.Exists(Path.Combine(_project.FullName, ".secret-profiles")));
    }

    [Fact]
    public async Task InvalidOverride_DoesNotFallBackToUserProfileOrWorkingDirectory()
    {
        Assert.Throws<InvalidOperationException>(() => DirectoryProfileStorage.GetStorageRoot(Path.GetPathRoot(_root.FullName)));
        foreach (var home in new[] { "relative", Path.Combine(_root.FullName, "missing") })
        {
            var result = await Run("save", home);
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("SM_HOME", result.Output);
        }

        Assert.Empty(_root.GetDirectories(".secret-profiles", SearchOption.AllDirectories));
    }

    private async Task<(int ExitCode, string Output)> Run(string command, string? smHome, string? home = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(SecretStorageService).Assembly.Location, command },
            WorkingDirectory = _project.FullName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.Environment["HOME"] = home ?? _root.FullName;
        if (smHome is null)
            start.Environment.Remove("SM_HOME");
        else
            start.Environment["SM_HOME"] = smHome;

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }

    public void Dispose() => _root.Delete(true);
}
