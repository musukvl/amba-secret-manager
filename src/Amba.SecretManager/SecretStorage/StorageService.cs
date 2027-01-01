using System.Text.Json;

namespace Amba.SecretManager.SecretStorage;

public class SecretStorageService(string storageRootDirectory)
{
    private const string WorkPrefix = ".amba-sm-";
    private const string Executables = ".amba-sm-executables.json";

    public SecretStorageService() : this(GetStorageRoot(Environment.GetEnvironmentVariable("SM_HOME"))) { }

    internal static string GetStorageRoot(string? configuredHome)
    {
        var home = configuredHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!Path.IsPathFullyQualified(home) || !Directory.Exists(home) || new DirectoryInfo(home).Parent is null)
            throw new InvalidOperationException("Cannot determine a valid home directory. Set SM_HOME to an existing absolute directory.");

        var fullHome = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        RejectLink(fullHome);
        return Path.Combine(fullHome, ".secret-profiles");
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Symbolic links and junctions are not allowed: '{path}'.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private string GetProfilePath(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile.EndsWith('.') || profile.EndsWith(' ') ||
            profile.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || profile.Any(char.IsControl) ||
            profile.StartsWith(WorkPrefix, StringComparison.OrdinalIgnoreCase) || IsDeviceName(profile))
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
        RejectLink(project);
        if (IsInside(project, storageRootDirectory) || IsInside(storageRootDirectory, project))
            throw new IOException("The project directory and profile storage must not overlap.");

        static bool IsInside(string parent, string child)
        {
            var relative = Path.GetRelativePath(parent, child);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                   !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
        }
    }

    private static IEnumerable<string> EnumerateFiles(DirectoryInfo directory, bool allFiles, bool loading)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            var secretDirectory = entry.Name.Equals(".secrets", comparison);
            var secretFile = entry.Name.EndsWith(".env", comparison);
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if (allFiles || secretDirectory || secretFile)
                    throw new IOException($"Cannot copy a symbolic link or junction: '{entry.FullName}'.");
                continue;
            }

            if (entry is DirectoryInfo child)
            {
                if (loading)
                    PrivateFiles.EnsureDirectory(child.FullName, restrictExisting: true);
                foreach (var file in EnumerateFiles(child, allFiles || secretDirectory, loading))
                    yield return file;
            }
            else if (allFiles || secretFile)
            {
                yield return entry.FullName;
            }
        }
    }

    public void SaveSecrets(string profile, string sourcePath, bool force = false)
    {
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException($"Source path '{sourcePath}' does not exist.");

        var profilePath = GetProfilePath(profile);
        CheckProjectDirectory(sourcePath);
        PrivateFiles.EnsureDirectory(storageRootDirectory, restrictExisting: true);

        var staging = Path.Combine(storageRootDirectory, $"{WorkPrefix}new-{Guid.NewGuid():N}");
        PrivateFiles.EnsureDirectory(staging);
        try
        {
            var executables = new List<string>();
            var hasFiles = false;
            foreach (var file in EnumerateFiles(new DirectoryInfo(sourcePath), allFiles: false, loading: false))
            {
                var relative = Path.GetRelativePath(sourcePath, file);
                var destination = Path.Combine(staging, relative);
                PrivateFiles.EnsureDirectory(Path.GetDirectoryName(destination)!);
                using var input = File.OpenRead(file);
                using var output = PrivateFiles.Create(destination);
                input.CopyTo(output);
                if (PrivateFiles.IsExecutable(file))
                    executables.Add(relative);
                hasFiles = true;
            }

            if (!hasFiles && !force)
                throw new InvalidOperationException("No secrets found. Nothing saved. Use --force to save an empty profile.");

            if (executables.Count > 0)
            {
                using var metadata = PrivateFiles.Create(Path.Combine(staging, Executables));
                JsonSerializer.Serialize(metadata, executables);
            }

            ReplaceProfile(staging, profilePath);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    internal static void ReplaceProfile(string staging, string profilePath)
    {
        if (!Directory.Exists(profilePath))
        {
            Directory.Move(staging, profilePath);
            return;
        }

        var backup = Path.Combine(Path.GetDirectoryName(profilePath)!, $"{WorkPrefix}old-{Guid.NewGuid():N}");
        Directory.Move(profilePath, backup);
        try
        {
            Directory.Move(staging, profilePath);
        }
        catch
        {
            try
            {
                Directory.Move(backup, profilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Could not restore the previous profile. Its backup is at '{backup}'.", ex);
            }
            throw;
        }

        try
        {
            Directory.Delete(backup, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Profile saved, but could not remove the previous backup at '{backup}'.", ex);
        }
    }

    public void LoadSecrets(string profile, string destinationPath)
    {
        var profilePath = GetProfilePath(profile);
        if (!Directory.Exists(profilePath))
            throw new DirectoryNotFoundException("Profile not found");

        CheckProjectDirectory(destinationPath);
        PrivateFiles.EnsureDirectory(storageRootDirectory, restrictExisting: true);
        PrivateFiles.EnsureDirectory(profilePath, restrictExisting: true);

        var files = new List<(string Source, string Relative, bool Executable)>();
        var executables = new HashSet<string>();
        foreach (var file in EnumerateFiles(new DirectoryInfo(profilePath), allFiles: true, loading: true))
        {
            var relative = Path.GetRelativePath(profilePath, file);
            var executable = PrivateFiles.IsExecutable(file);
            PrivateFiles.Restrict(file, executable);
            if (relative == Executables)
            {
                using var metadata = File.OpenRead(file);
                executables = JsonSerializer.Deserialize<HashSet<string>>(metadata) ?? [];
                continue;
            }

            CheckDestination(destinationPath, relative);
            files.Add((file, relative, executable));
        }

        foreach (var (source, relative, executable) in files)
        {
            CheckDestination(destinationPath, relative);
            PrivateFiles.Restore(source, Path.Combine(destinationPath, relative), executable || executables.Contains(relative));
        }
    }

    private static void CheckDestination(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            RejectLink(path);
        }
    }

    public bool ProfileExists(string profile) =>
        Directory.Exists(GetProfilePath(profile));

    public IEnumerable<string> ListProfiles()
    {
        RejectLink(storageRootDirectory);
        if (!Directory.Exists(storageRootDirectory))
            return [];

        return new DirectoryInfo(storageRootDirectory).EnumerateDirectories()
            .Where(dir => !dir.Name.StartsWith(WorkPrefix, StringComparison.OrdinalIgnoreCase) &&
                          !dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(dir => dir.Name)
            .Order();
    }
}
