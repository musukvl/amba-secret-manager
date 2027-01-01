using System.Text.Json;

namespace Amba.SecretManager.SecretStorage;

public sealed class DirectoryProfileStorage(string storageRootDirectory) : IProfileStorage
{
    private const string Executables = ".amba-sm-executables.json";

    public string LocalPath { get; } = Path.GetFullPath(storageRootDirectory);

    public DirectoryProfileStorage() : this(GetStorageRoot(Environment.GetEnvironmentVariable("AMBA_SM_HOME"))) { }

    internal static string GetStorageRoot(string? configuredHome)
    {
        var home = configuredHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!Path.IsPathFullyQualified(home) || !Directory.Exists(home) || new DirectoryInfo(home).Parent is null)
            throw new InvalidOperationException("Cannot determine a valid home directory. Set AMBA_SM_HOME to an existing absolute directory.");

        var fullHome = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        PrivateFiles.RejectLink(fullHome);
        return Path.Combine(fullHome, ".secret-profiles");
    }

    private string GetProfilePath(string profile)
    {
        ProfileName.Validate(profile);
        PrivateFiles.RejectLink(LocalPath);
        var path = Path.Combine(LocalPath, profile);
        PrivateFiles.RejectLink(path);
        return path;
    }

    public void Save(string profile, IReadOnlyList<SecretFile> files)
    {
        var profilePath = GetProfilePath(profile);
        PrivateFiles.EnsureDirectory(LocalPath, restrictExisting: true);

        var staging = Path.Combine(LocalPath, $"{ProfileName.WorkPrefix}new-{Guid.NewGuid():N}");
        PrivateFiles.EnsureDirectory(staging);
        try
        {
            var executables = new List<string>();
            foreach (var file in files)
            {
                var destination = PrivateFiles.ResolvePath(staging, file.RelativePath);
                PrivateFiles.EnsureDirectory(Path.GetDirectoryName(destination)!);
                using var input = file.OpenRead();
                using var output = PrivateFiles.Create(destination);
                input.CopyTo(output);
                if (file.Executable)
                    executables.Add(file.RelativePath);
            }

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

        var backup = Path.Combine(Path.GetDirectoryName(profilePath)!, $"{ProfileName.WorkPrefix}old-{Guid.NewGuid():N}");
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

    public IReadOnlyList<SecretFile> Load(string profile)
    {
        var profilePath = GetProfilePath(profile);
        if (!Directory.Exists(profilePath))
            throw new DirectoryNotFoundException("Profile not found");

        PrivateFiles.EnsureDirectory(LocalPath, restrictExisting: true);
        PrivateFiles.EnsureDirectory(profilePath, restrictExisting: true);

        var executables = new HashSet<string>();
        var files = new List<SecretFile>();
        foreach (var path in ReadProfileFiles(new DirectoryInfo(profilePath), restrict: true))
        {
            var file = PrivateFiles.Describe(profilePath, path);
            PrivateFiles.Restrict(path, file.Executable);
            if (file.RelativePath == Executables)
            {
                using var metadata = file.OpenRead();
                executables = JsonSerializer.Deserialize<HashSet<string>>(metadata) ?? [];
            }
            else
                files.Add(file);
        }

        for (var i = 0; i < files.Count; i++)
        {
            if (executables.Contains(files[i].RelativePath))
                files[i] = files[i] with { Executable = true };
        }
        return files;
    }

    public IReadOnlyList<ProfileEntry> Describe(string profile)
    {
        var root = GetProfilePath(profile);
        return ReadProfileFiles(new DirectoryInfo(root), restrict: false)
            .Select(path => new ProfileEntry(Path.GetRelativePath(root, path), new FileInfo(path).Length))
            .Where(entry => entry.RelativePath != Executables)
            .ToArray();
    }

    private static IEnumerable<string> ReadProfileFiles(DirectoryInfo directory, bool restrict)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            PrivateFiles.RejectLink(entry.FullName);
            if (entry is DirectoryInfo child)
            {
                if (restrict)
                    PrivateFiles.EnsureDirectory(child.FullName, restrictExisting: true);
                foreach (var file in ReadProfileFiles(child, restrict))
                    yield return file;
            }
            else
                yield return entry.FullName;
        }
    }

    public bool Exists(string profile) =>
        Directory.Exists(GetProfilePath(profile));

    public IEnumerable<string> ListProfiles()
    {
        PrivateFiles.RejectLink(LocalPath);
        if (!Directory.Exists(LocalPath))
            return [];

        return new DirectoryInfo(LocalPath).EnumerateDirectories()
            .Where(dir => !dir.Name.StartsWith(ProfileName.WorkPrefix, StringComparison.OrdinalIgnoreCase) &&
                          !dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(dir => dir.Name);
    }
}
