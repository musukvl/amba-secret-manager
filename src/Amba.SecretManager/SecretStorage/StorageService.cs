namespace Amba.SecretManager.SecretStorage;

public class SecretStorageService(IProfileStorage storage)
{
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
