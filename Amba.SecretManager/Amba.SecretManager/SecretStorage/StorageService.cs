using System.Security.AccessControl;
using System.Security.Principal;

namespace Amba.SecretManager.SecretStorage;

public class SecretStorageService(string storageRootDirectory)
{
    private const UnixFileMode FileMode600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode DirectoryMode700 = FileMode600 | UnixFileMode.UserExecute;

    public SecretStorageService() : this(GetStorageRoot(Environment.GetEnvironmentVariable("SM_HOME"))) { }

    internal static string GetStorageRoot(string? configuredHome)
    {
        var home = configuredHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!Path.IsPathFullyQualified(home) || !Directory.Exists(home) || new DirectoryInfo(home).Parent is null)
            throw new InvalidOperationException("Cannot determine a valid home directory. Set SM_HOME to an existing absolute directory.");

        return Path.Combine(Path.GetFullPath(home), ".secret-profiles");
    }

    private static void RejectLink(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Storage and profile directories must not be symbolic links or junctions.");
    }

    private string GetProfilePath(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile.EndsWith('.') || profile.EndsWith(' ') ||
            profile.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || profile.Any(char.IsControl) ||
            IsDeviceName(profile))
            throw new ArgumentException("Invalid profile name. Use a single directory name.");

        RejectLink(storageRootDirectory);
        var path = Path.Combine(storageRootDirectory, profile);
        RejectLink(path);
        return path;
    }

    private static bool IsDeviceName(string profile)
    {
        var name = profile.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
               name.Length == 4 && (name[..3] is "COM" or "LPT") && "123456789¹²³".Contains(name[3]);
    }

    private void CheckProjectDirectory(string project)
    {
        if (IsInside(project, storageRootDirectory) || IsInside(storageRootDirectory, project))
            throw new IOException("The project directory and profile storage must not overlap.");

        static bool IsInside(string parent, string child)
        {
            var relative = Path.GetRelativePath(parent, child);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                   !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
        }
    }

    private void EnsurePrivateStorage()
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            var root = security.CreateDirectory(storageRootDirectory);
            root.SetAccessControl(security);
        }
        else
        {
            Directory.CreateDirectory(storageRootDirectory, DirectoryMode700);
            File.SetUnixFileMode(storageRootDirectory, DirectoryMode700);
        }
    }

    private static void CreateProfileDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        var parent = Path.GetDirectoryName(path);
        if (parent is not null && !Directory.Exists(parent))
            CreateProfileDirectory(parent);
        Directory.CreateDirectory(path, DirectoryMode700);
    }

    public void SaveSecrets(string profile, string sourcePath)
    {
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException($"Source path '{sourcePath}' does not exist.");

        var profilePath = GetProfilePath(profile);
        CheckProjectDirectory(sourcePath);
        EnsurePrivateStorage();

        if (Directory.Exists(profilePath))
            Directory.Delete(profilePath, true);

        CreateProfileDirectory(profilePath);

        foreach (var file in Directory.GetFiles(sourcePath, "*.env", SearchOption.AllDirectories))
            SaveFile(file);

        foreach (var dir in Directory.GetDirectories(sourcePath, ".secrets", SearchOption.AllDirectories))
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                SaveFile(file);
        }

        void SaveFile(string file)
        {
            var destFile = Path.Combine(profilePath, Path.GetRelativePath(sourcePath, file));
            CreateProfileDirectory(Path.GetDirectoryName(destFile)!);
            File.Copy(file, destFile, true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(destFile, FileMode600);
        }
    }

    public void LoadSecrets(string profile, string destinationPath)
    {
        var profilePath = GetProfilePath(profile);
        if (!Directory.Exists(profilePath))
            throw new DirectoryNotFoundException("Profile not found");

        CheckProjectDirectory(destinationPath);

        foreach (var file in Directory.GetFiles(profilePath, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(profilePath, file);
            var destFile = Path.Combine(destinationPath, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
            File.Copy(file, destFile, true);
        }
    }

    public bool ProfileExists(string profile) =>
        Directory.Exists(GetProfilePath(profile));

    public IEnumerable<string> ListProfiles()
    {
        RejectLink(storageRootDirectory);
        if (!Directory.Exists(storageRootDirectory))
            return [];

        return Directory.GetDirectories(storageRootDirectory)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Cast<string>()
            .Order();
    }
}
