namespace Amba.SecretManager.SecretStorage;

public class SecretStorageService(IProfileStorage storage)
{
    internal void CreateProfile(string profile)
    {
        if (ProfileExists(profile))
            throw new InvalidOperationException("Profile already exists.");
        storage.CreateProfile(profile);
    }

    internal IEnumerable<string> Diff(string profile, string sourcePath)
    {
        ProfileName.Validate(profile);
        CheckProjectDirectory(sourcePath);
        var saved = storage.Exists(profile) ? storage.ReadProfile(profile) : [];
        return ProfileDiff.Compare(saved, SecretFileScanner.Scan(sourcePath));
    }

    public void SaveSecrets(string profile, string sourcePath, bool force = false)
    {
        ProfileName.Validate(profile);
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException($"Source path '{sourcePath}' does not exist.");

        CheckProjectDirectory(sourcePath);
        var files = SecretFileScanner.Scan(sourcePath).ToArray();
        if (files.Length == 0 && !force)
            throw new InvalidOperationException("No secrets found. Nothing saved. Use --force to save an empty profile.");

        storage.Save(profile, files);
    }

    public void LoadSecrets(string profile, string destinationPath)
    {
        ProfileName.Validate(profile);
        CheckProjectDirectory(destinationPath);

        var files = storage.Load(profile);
        foreach (var file in files)
            PrivateFiles.ResolvePath(destinationPath, file.RelativePath);

        foreach (var file in files)
            PrivateFiles.Restore(file, PrivateFiles.ResolvePath(destinationPath, file.RelativePath));
    }

    public bool ProfileExists(string profile)
    {
        ProfileName.Validate(profile);
        return storage.Exists(profile);
    }

    public IReadOnlyList<ProfileEntry> Describe(string profile)
    {
        ProfileName.Validate(profile);
        return storage.Describe(profile);
    }

    public IEnumerable<string> ListProfiles() => storage.ListProfiles().Order();

    internal IEnumerable<string> ListEntries(string address)
    {
        var path = ProfilePath.Parse(address.EndsWith('/') ? address[..^1] : address);
        if (!storage.Exists(path.Profile))
            throw new DirectoryNotFoundException("Profile not found");

        if (!address.EndsWith('/') && ProfilePath.IsEnv(path.Path) && storage.ReadFile(path.Profile, path.Path) is { } bytes)
            return new EnvFile(bytes).Keys;

        var prefix = path.Path.Length == 0 ? "" : path.Path + "/";
        var children = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in storage.Describe(path.Profile))
        {
            var name = entry.RelativePath.Replace(Path.DirectorySeparatorChar, '/');
            if (!name.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var child = name[prefix.Length..];
            var slash = child.IndexOf('/');
            children.Add(slash < 0 ? child : child[..(slash + 1)]);
        }
        if (children.Count == 0 && prefix.Length != 0)
            throw new DirectoryNotFoundException("Expected a stored directory or an env file.");
        return children;
    }

    internal string GetValue(string address)
    {
        var (file, key) = ProfilePath.ParseKey(address);
        var bytes = storage.ReadFile(file.Profile, file.Path) ?? throw new FileNotFoundException("File not found in profile.");
        return new EnvFile(bytes).Get(key);
    }

    internal void SetValue(string address, Func<string> readValue)
    {
        var (file, key) = ProfilePath.ParseKey(address);
        var original = storage.ReadFile(file.Profile, file.Path);
        if (original is null && storage.Exists(file.Profile))
        {
            foreach (var entry in storage.Describe(file.Profile))
            {
                var path = entry.RelativePath.Replace(Path.DirectorySeparatorChar, '/');
                if (path.StartsWith(file.Path + "/", StringComparison.Ordinal) || file.Path.StartsWith(path + "/", StringComparison.Ordinal))
                    throw new IOException("File and directory paths conflict in this profile.");
            }
        }
        var env = new EnvFile(original ?? []);
        storage.WriteFile(file.Profile, file.Path, original, env.Set(key, readValue()));
    }

    private void CheckProjectDirectory(string project)
    {
        PrivateFiles.RejectLink(project);
        if (storage.LocalPath is not { } storageRootDirectory)
            return;

        if (IsInside(project, storageRootDirectory) || IsInside(storageRootDirectory, project))
            throw new IOException("The project directory and profile storage must not overlap.");

        static bool IsInside(string parent, string child)
        {
            var relative = Path.GetRelativePath(parent, child);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                   !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
        }
    }
}
