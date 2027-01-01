namespace Amba.SecretManager.SecretStorage;

internal static class SecretFileScanner
{
    public static IEnumerable<SecretFile> Scan(string root) => Scan(root, new DirectoryInfo(root), false);

    private static IEnumerable<SecretFile> Scan(string root, DirectoryInfo directory, bool allFiles)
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
                foreach (var file in Scan(root, child, allFiles || secretDirectory))
                    yield return file;
            }
            else if (allFiles || secretFile)
            {
                yield return PrivateFiles.Describe(root, entry.FullName);
            }
        }
    }
}
