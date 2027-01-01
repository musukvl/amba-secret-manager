using System.Text.Json;

namespace Amba.SecretManager.SecretStorage;

public sealed class DirectoryProfileStorage(string storageRootDirectory) : IProfileStorage
{
    private const string Executables = ".amba-sm-executables.json";

    public string LocalPath { get; } = Path.GetFullPath(storageRootDirectory);

    public DirectoryProfileStorage() : this(new StorageConfiguration(Environment.GetEnvironmentVariable("AMBA_SM_HOME")).ProfilesPath) { }

    private string GetProfilePath(string profile)
    {
        ProfileName.Validate(profile);
        PrivateFiles.RejectLink(LocalPath);
        var path = Path.Combine(LocalPath, profile);
        PrivateFiles.RejectLink(path);
        return path;
    }

    public void CreateProfile(string profile)
    {
        ProfileName.Validate(profile);
        Import([profile], _ => [], overwrite: false);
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
                    executables.Add(Path.GetRelativePath(staging, destination));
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

    internal void Import(string[] profiles, Func<string, IReadOnlyList<SecretFile>> load, bool overwrite)
    {
        PrivateFiles.EnsureDirectory(LocalPath, restrictExisting: true);
        var staging = new DirectoryProfileStorage(Path.Combine(LocalPath, $"{ProfileName.WorkPrefix}import-{Guid.NewGuid():N}"));
        try
        {
            foreach (var profile in profiles)
            {
                if (staging.Exists(profile) || File.Exists(GetProfilePath(profile)))
                    throw new IOException($"Profile name conflicts with another path: '{profile}'.");
                staging.Save(profile, load(profile));
            }

            foreach (var profile in profiles)
            {
                var staged = staging.GetProfilePath(profile);
                var target = GetProfilePath(profile);
                if (overwrite)
                    ReplaceProfile(staged, target);
                else
                    Directory.Move(staged, target);
            }
        }
        finally
        {
            if (Directory.Exists(staging.LocalPath))
                Directory.Delete(staging.LocalPath, recursive: true);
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

    public IReadOnlyList<SecretFile> Load(string profile) => ReadProfile(profile, restrict: true);

    public IReadOnlyList<SecretFile> ReadProfile(string profile) => ReadProfile(profile, restrict: false);

    private IReadOnlyList<SecretFile> ReadProfile(string profile, bool restrict)
    {
        var profilePath = GetProfilePath(profile);
        if (!Directory.Exists(profilePath))
            throw new DirectoryNotFoundException("Profile not found");

        if (restrict)
        {
            PrivateFiles.EnsureDirectory(LocalPath, restrictExisting: true);
            PrivateFiles.EnsureDirectory(profilePath, restrictExisting: true);
        }

        var executables = new HashSet<string>();
        var files = new List<SecretFile>();
        foreach (var path in ReadProfileFiles(new DirectoryInfo(profilePath), restrict))
        {
            var file = PrivateFiles.Describe(profilePath, path);
            if (restrict)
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

    public byte[]? ReadFile(string profile, string path)
    {
        var file = PrivateFiles.ResolvePath(GetProfilePath(profile), path);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    public void WriteFile(string profile, string path, byte[]? original, byte[] replacement)
    {
        var root = GetProfilePath(profile);
        var destination = PrivateFiles.ResolvePath(root, path);
        if (original is not null && !File.ReadAllBytes(destination).AsSpan().SequenceEqual(original))
            throw new IOException("The stored file changed. Retry the edit.");

        var executable = original is not null && PrivateFiles.Describe(root, destination).Executable;
        var file = new SecretFile(path, executable, () => new MemoryStream(replacement, writable: false));
        if (original is null && !Directory.Exists(root))
            Import([profile], _ => [file], overwrite: false);
        else
            PrivateFiles.Restore(file, destination, overwrite: original is not null);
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
