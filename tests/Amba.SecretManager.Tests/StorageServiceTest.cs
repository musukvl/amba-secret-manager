using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Amba.SecretManager.SecretStorage;
using Xunit;

namespace Amba.SecretManager.Tests;

public class StorageServiceTest : IDisposable
{
    private readonly string _testRepoPath;
    private readonly string _storagePath;
    private readonly SecretStorageService _service;

    public StorageServiceTest()
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        _testRepoPath = Path.Combine(Path.GetTempPath(), $"AmbaTestRepo_{id}");
        _storagePath = Path.Combine(Path.GetTempPath(), $"AmbaTestStorage_{id}");

        Directory.CreateDirectory(_testRepoPath);
        Directory.CreateDirectory(_storagePath);

        _service = new SecretStorageService(new DirectoryProfileStorage(_storagePath));

        CreateTestRepository();
    }

    private void CreateTestRepository()
    {
        // Root .env
        WriteFile(Path.Combine(_testRepoPath, ".env"), "APP_ENV=development\nDEBUG=true");

        // Non-secret files (should not be copied)
        WriteFile(Path.Combine(_testRepoPath, "test.sln"), "solution");

        // Backend with .env and .secrets
        var backend = CreateDir(Path.Combine(_testRepoPath, "backend"));
        WriteFile(Path.Combine(backend, ".env"), "DB_HOST=localhost");
        WriteFile(Path.Combine(backend, "Program.cs"), "app");

        var backendSecrets = CreateDir(Path.Combine(backend, ".secrets"));
        WriteFile(Path.Combine(backendSecrets, "api_keys.json"), "{\"key\":\"val\"}");
        WriteFile(Path.Combine(backendSecrets, "db_creds.json"), "{\"user\":\"admin\"}");

        // Nested .secrets subdirectory
        var nestedSecrets = CreateDir(Path.Combine(backendSecrets, "nested"));
        WriteFile(Path.Combine(nestedSecrets, "deep.json"), "{\"deep\":true}");

        // Backend/Services/.secrets
        var services = CreateDir(Path.Combine(backend, "Services"));
        var serviceSecrets = CreateDir(Path.Combine(services, ".secrets"));
        WriteFile(Path.Combine(serviceSecrets, "smtp.json"), "{}");

        // Frontend with .env
        var frontend = CreateDir(Path.Combine(_testRepoPath, "frontend"));
        WriteFile(Path.Combine(frontend, ".env"), "API_URL=http://localhost:5000");
        WriteFile(Path.Combine(frontend, "packages.json"), "{}");
    }

    [Fact]
    public void KeyAccess_RejectsLinkedFilesAndParentDirectories()
    {
        if (OperatingSystem.IsWindows())
            return;

        _service.CreateProfile("demo");
        var root = Path.Combine(_storagePath, "demo");
        var target = Path.Combine(_testRepoPath, ".env");
        File.CreateSymbolicLink(Path.Combine(root, ".env"), target);
        Directory.CreateSymbolicLink(Path.Combine(root, "sub"), _testRepoPath);
        foreach (var address in new[] { "demo/.env:APP_ENV", "demo/sub/.env:APP_ENV" })
        {
            Assert.Throws<IOException>(() => _service.GetValue(address));
            Assert.Throws<IOException>(() => _service.SetValue(address, () => "changed"));
        }
        Assert.Equal("APP_ENV=development\nDEBUG=true", File.ReadAllText(target));
    }

    [Fact]
    public void SaveSecrets_RestrictsStorageAndNestedSecretsToCurrentUser()
    {
        _service.SaveSecrets("myapp", _testRepoPath);
        var nestedFile = Path.Combine(_storagePath, "myapp", "backend", ".secrets", "nested", "deep.json");

        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var root = new DirectoryInfo(_storagePath).GetAccessControl();
            Assert.True(root.AreAccessRulesProtected);
            foreach (var acl in new FileSystemSecurity[] { root, new FileInfo(nestedFile).GetAccessControl() })
            {
                var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
                var rule = Assert.Single(rules);
                Assert.Equal(identity.User, rule.IdentityReference);
                Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
                Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
            }
            return;
        }

        var fileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var directories = Directory.GetDirectories(_storagePath, "*", SearchOption.AllDirectories).Append(_storagePath);
        foreach (var directory in directories)
            Assert.Equal(fileMode | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        foreach (var file in Directory.GetFiles(_storagePath, "*", SearchOption.AllDirectories))
            Assert.Equal(fileMode, File.GetUnixFileMode(file));
    }

    [Fact]
    public void OverlappingProjectAndStorage_AreRejectedBeforeDeletingSecrets()
    {
        _service.SaveSecrets("myapp", _testRepoPath);
        var profile = Path.Combine(_storagePath, "myapp");
        Assert.Throws<IOException>(() => _service.SaveSecrets("myapp", profile));
        Assert.Throws<IOException>(() => _service.LoadSecrets("myapp", _storagePath));
        Assert.True(File.Exists(Path.Combine(profile, ".env")));

        var storage = Path.Combine(_testRepoPath, ".secret-profiles");
        var nested = new SecretStorageService(new DirectoryProfileStorage(storage));
        Assert.Throws<IOException>(() => nested.SaveSecrets("myapp", _testRepoPath));
        Assert.False(Directory.Exists(storage));
    }

    [Fact]
    public void LinkedProfileOrStorage_CannotRedirectSecretOperations()
    {
        if (OperatingSystem.IsWindows())
            return;

        var link = Path.Combine(_storagePath, "linked");
        Directory.CreateSymbolicLink(link, _testRepoPath);
        Assert.Throws<IOException>(() => _service.SaveSecrets("linked", _testRepoPath));
        Assert.Throws<IOException>(() => _service.LoadSecrets("linked", _testRepoPath));
        var linkedStorage = new SecretStorageService(new DirectoryProfileStorage(link));
        Assert.Throws<IOException>(() => linkedStorage.SaveSecrets("myapp", _testRepoPath));
        Assert.Throws<IOException>(() => linkedStorage.ListProfiles());
        Assert.True(File.Exists(Path.Combine(_testRepoPath, ".env")));
    }

    [Fact]
    public async Task DirectoryLink_CannotRedirectLoadOrActAsHome()
    {
        _service.SaveSecrets("prod", _testRepoPath);
        var link = Path.Combine(_testRepoPath, "frontend");
        Directory.Delete(link, recursive: true);
        if (OperatingSystem.IsWindows())
        {
            using var command = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /J frontend backend")
            {
                WorkingDirectory = _testRepoPath,
                UseShellExecute = false
            })!;
            await command.WaitForExitAsync();
            Assert.Equal(0, command.ExitCode);
        }
        else
            Directory.CreateSymbolicLink(link, Path.Combine(_testRepoPath, "backend"));

        Assert.Throws<IOException>(() => new StorageConfiguration(link));
        Assert.Throws<IOException>(() => _service.LoadSecrets("prod", _testRepoPath));
        Assert.Equal("DB_HOST=localhost", File.ReadAllText(Path.Combine(_testRepoPath, "backend", ".env")));
    }

    [Fact]
    public void InternalDirectories_CannotBeListedLoadedOrReplacedAsProfiles()
    {
        const string backup = ".amba-sm-old-backup";
        var directory = Directory.CreateDirectory(Path.Combine(_storagePath, backup));
        var file = Path.Combine(directory.FullName, ".env");
        File.WriteAllText(file, "backup");
        Directory.CreateDirectory(Path.Combine(_storagePath, ".amba-sm-new-staging"));

        Assert.Empty(_service.ListProfiles());
        Assert.Throws<ArgumentException>(() => _service.SaveSecrets(backup, _testRepoPath, force: true));
        Assert.Throws<ArgumentException>(() => _service.LoadSecrets(backup, _testRepoPath));
        Assert.Equal("backup", File.ReadAllText(file));
    }

    [Fact]
    public void LoadSecrets_RejectsUnsafeProviderPathsBeforeRestoringAnyFile()
    {
        var storage = new MemoryProfileStorage();
        var service = new SecretStorageService(storage);
        var local = Path.Combine(_testRepoPath, ".env");
        var outside = Path.Combine(_storagePath, "outside.env");
        var relative = Path.GetRelativePath(_testRepoPath, outside);
        foreach (var path in new[] { relative, outside })
        {
            storage.Save("bad", [
                new SecretFile(".env", false, () => new MemoryStream([1])),
                new SecretFile(path, false, () => new MemoryStream([2]))
            ]);

            Assert.Throws<InvalidDataException>(() => service.LoadSecrets("bad", _testRepoPath));
            Assert.Equal("APP_ENV=development\nDEBUG=true", File.ReadAllText(local));
            Assert.False(File.Exists(outside));
        }
    }

    [Fact]
    public void DirectoryStorage_RejectsInvalidFilePathsWithoutReplacingProfile()
    {
        var storage = new DirectoryProfileStorage(_storagePath);
        _service.SaveSecrets("prod", _testRepoPath);
        var file = new SecretFile("../outside.env", false, () => new MemoryStream([1]));

        Assert.Throws<InvalidDataException>(() => storage.Save("prod", [file]));
        Assert.False(File.Exists(Path.Combine(_storagePath, "outside.env")));
        Assert.True(File.Exists(Path.Combine(_storagePath, "prod", ".env")));
    }

    [Fact]
    public void FailedSave_PreservesCompletePreviousProfileAndCleansStaging()
    {
        _service.SaveSecrets("prod", _testRepoPath);
        File.WriteAllText(Path.Combine(_testRepoPath, ".env"), "changed");
        var locked = Path.Combine(_testRepoPath, "backend", ".secrets", "nested", "deep.json");
        using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => _service.SaveSecrets("prod", _testRepoPath, force: true));

        Assert.Single(Directory.GetDirectories(_storagePath));
        _service.LoadSecrets("prod", _testRepoPath);
        Assert.Equal("APP_ENV=development\nDEBUG=true", File.ReadAllText(Path.Combine(_testRepoPath, ".env")));
        Assert.Equal("{\"deep\":true}", File.ReadAllText(locked));
    }

    [Fact]
    public void FailedProfileMove_RollsBackToOriginalDirectory()
    {
        _service.SaveSecrets("prod", _testRepoPath);
        var profile = Path.Combine(_storagePath, "prod");
        var missing = Path.Combine(_storagePath, "missing");

        Assert.ThrowsAny<IOException>(() => DirectoryProfileStorage.ReplaceProfile(missing, profile));

        Assert.Single(Directory.GetDirectories(_storagePath));
        Assert.True(File.Exists(Path.Combine(profile, ".env")));
    }

    [Fact]
    public void LoadSecrets_RestrictsBothLegacyAndRestoredFiles()
    {
        var profile = Directory.CreateDirectory(Path.Combine(_storagePath, "legacy"));
        var original = Path.Combine(profile.FullName, ".env");
        var restored = Path.Combine(_testRepoPath, ".env");
        File.WriteAllText(original, "DEMO=value");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(original, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        _service.LoadSecrets("legacy", _testRepoPath);
        Assert.Equal("DEMO=value", File.ReadAllText(restored));
        foreach (var file in new[] { original, restored })
        {
            if (OperatingSystem.IsWindows())
            {
                using var identity = WindowsIdentity.GetCurrent();
                var acl = new FileInfo(file).GetAccessControl();
                Assert.True(acl.AreAccessRulesProtected);
                var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
                Assert.Equal(identity.User, Assert.Single(rules).IdentityReference);
            }
            else
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }
    }

    [Fact]
    public void ExecutableSecret_RestoresOnlyOwnerExecuteAndKeepsStoredFilePrivate()
    {
        if (OperatingSystem.IsWindows())
            return;

        var script = Path.Combine(_testRepoPath, "backend", ".secrets", "helper.sh");
        File.WriteAllText(script, "test");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(script, mode | UnixFileMode.UserExecute | UnixFileMode.OtherExecute);
        _service.SaveSecrets("prod", _testRepoPath);
        var copy = Path.Combine(_storagePath, "prod", "backend", ".secrets", "helper.sh");
        Assert.Equal(mode, File.GetUnixFileMode(copy));
        File.Delete(script);

        _service.LoadSecrets("prod", _testRepoPath);
        Assert.Equal(mode | UnixFileMode.UserExecute, File.GetUnixFileMode(script));
        Assert.Empty(Directory.GetFiles(_testRepoPath, ".amba-sm-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void SaveSecrets_DoesNotFollowLinkedDirectoriesOrSecretFiles()
    {
        if (OperatingSystem.IsWindows())
            return;

        Directory.CreateSymbolicLink(Path.Combine(_testRepoPath, "loop"), _testRepoPath);
        _service.SaveSecrets("prod", _testRepoPath);
        Assert.False(Directory.Exists(Path.Combine(_storagePath, "prod", "loop")));
        var link = Path.Combine(_testRepoPath, "backend", ".secrets", "linked");
        Directory.CreateSymbolicLink(link, _storagePath);
        Assert.Throws<IOException>(() => _service.SaveSecrets("prod", _testRepoPath));
        Directory.Delete(link);
        File.CreateSymbolicLink(Path.Combine(_testRepoPath, "broken.env"), Path.Combine(_testRepoPath, "missing"));
        Assert.Throws<IOException>(() => _service.SaveSecrets("prod", _testRepoPath));
        Assert.True(File.Exists(Path.Combine(_storagePath, "prod", ".env")));
    }

    [Fact]
    public void LoadSecrets_RejectsLinkedFilesAndParentsBeforeOverwritingAnything()
    {
        if (OperatingSystem.IsWindows())
            return;

        _service.SaveSecrets("prod", _testRepoPath);
        var local = Path.Combine(_testRepoPath, ".env");
        File.WriteAllText(local, "local");
        var frontend = Path.Combine(_testRepoPath, "frontend");
        var outside = Directory.CreateDirectory(Path.Combine(_storagePath, "other"));
        var other = Path.Combine(outside.FullName, ".env");
        File.WriteAllText(other, "untouched");
        Directory.Delete(frontend, true);
        Directory.CreateSymbolicLink(frontend, outside.FullName);
        Assert.Throws<IOException>(() => _service.LoadSecrets("prod", _testRepoPath));
        Directory.Delete(frontend);

        var linked = Path.Combine(Directory.CreateDirectory(frontend).FullName, ".env");
        File.CreateSymbolicLink(linked, other);
        Assert.Throws<IOException>(() => _service.LoadSecrets("prod", _testRepoPath));
        File.Delete(linked);

        File.CreateSymbolicLink(Path.Combine(_storagePath, "prod", "backend", "linked.env"), other);
        Assert.Throws<IOException>(() => _service.LoadSecrets("prod", _testRepoPath));
        Assert.Equal("untouched", File.ReadAllText(other));
        Assert.Equal("local", File.ReadAllText(local));
    }

    [Fact]
    public void SaveSecrets_CopiesEnvFiles()
    {
        _service.SaveSecrets("myapp", _testRepoPath);

        var profilePath = Path.Combine(_storagePath, "myapp");
        Assert.True(File.Exists(Path.Combine(profilePath, ".env")));
        Assert.True(File.Exists(Path.Combine(profilePath, "backend", ".env")));
        Assert.True(File.Exists(Path.Combine(profilePath, "frontend", ".env")));
    }

    [Fact]
    public void SaveSecrets_CopiesSecretDirectoriesRecursively()
    {
        _service.SaveSecrets("myapp", _testRepoPath);

        var profilePath = Path.Combine(_storagePath, "myapp");
        Assert.True(File.Exists(Path.Combine(profilePath, "backend", ".secrets", "api_keys.json")));
        Assert.True(File.Exists(Path.Combine(profilePath, "backend", ".secrets", "db_creds.json")));
        Assert.True(File.Exists(Path.Combine(profilePath, "backend", ".secrets", "nested", "deep.json")));
        Assert.True(File.Exists(Path.Combine(profilePath, "backend", "Services", ".secrets", "smtp.json")));
    }

    [Fact]
    public void SaveSecrets_DoesNotCopyNonSecretFiles()
    {
        _service.SaveSecrets("myapp", _testRepoPath);

        var profilePath = Path.Combine(_storagePath, "myapp");
        Assert.False(File.Exists(Path.Combine(profilePath, "test.sln")));
        Assert.False(File.Exists(Path.Combine(profilePath, "backend", "Program.cs")));
        Assert.False(File.Exists(Path.Combine(profilePath, "frontend", "packages.json")));
    }

    [Fact]
    public void SaveSecrets_CleanReplacesExistingProfile()
    {
        _service.SaveSecrets("myapp", _testRepoPath);

        // Add a stale file into the profile
        var staleFile = Path.Combine(_storagePath, "myapp", "stale.env");
        File.WriteAllText(staleFile, "old");

        // Save again — should delete the stale file
        _service.SaveSecrets("myapp", _testRepoPath);

        Assert.False(File.Exists(staleFile));
    }

    [Fact]
    public void LoadSecrets_RestoresFiles()
    {
        _service.SaveSecrets("myapp", _testRepoPath);

        var dest = Path.Combine(Path.GetTempPath(), $"AmbaLoadTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dest);

        try
        {
            _service.LoadSecrets("myapp", dest);

            Assert.Equal("APP_ENV=development\nDEBUG=true", File.ReadAllText(Path.Combine(dest, ".env")));
            Assert.Equal("DB_HOST=localhost", File.ReadAllText(Path.Combine(dest, "backend", ".env")));
            Assert.True(File.Exists(Path.Combine(dest, "backend", ".secrets", "api_keys.json")));
            Assert.True(File.Exists(Path.Combine(dest, "backend", ".secrets", "nested", "deep.json")));
        }
        finally
        {
            Directory.Delete(dest, true);
        }
    }

    [Fact]
    public void LoadSecrets_ThrowsWhenProfileNotFound()
    {
        var ex = Assert.Throws<DirectoryNotFoundException>(() =>
            _service.LoadSecrets("nonexistent", _testRepoPath));

        Assert.Equal("Profile not found", ex.Message);
    }

    [Fact]
    public void ProfileExists_ReturnsTrueForExistingProfile()
    {
        _service.SaveSecrets("myapp", _testRepoPath);
        Assert.True(_service.ProfileExists("myapp"));
    }

    [Fact]
    public void ProfileExists_ReturnsFalseForMissingProfile()
    {
        Assert.False(_service.ProfileExists("nope"));
    }

    [Fact]
    public void ListProfiles_ReturnsAllProfilesSorted()
    {
        _service.SaveSecrets("beta", _testRepoPath);
        _service.SaveSecrets("alpha", _testRepoPath);

        var profiles = _service.ListProfiles().ToList();

        Assert.Equal(["alpha", "beta"], profiles);
    }

    [Fact]
    public void ListProfiles_ReturnsEmptyWhenNoProfiles()
    {
        var emptyStorage = Path.Combine(Path.GetTempPath(), $"AmbaEmpty_{Guid.NewGuid():N}");
        var svc = new SecretStorageService(new DirectoryProfileStorage(emptyStorage));

        Assert.Empty(svc.ListProfiles());
    }

    private static string CreateDir(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    private static void WriteFile(string path, string content) =>
        File.WriteAllText(path, content, Encoding.UTF8);

    public void Dispose()
    {
        if (Directory.Exists(_testRepoPath))
            Directory.Delete(_testRepoPath, true);
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, true);
    }
}
