using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Amba.SecretManager.SecretStorage;

internal static class PrivateFiles
{
    private const UnixFileMode ReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerOnly = ReadWrite | UnixFileMode.UserExecute;

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule OwnerRule(InheritanceFlags inheritance)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
            inheritance, PropagationFlags.None, AccessControlType.Allow);
    }

    [SupportedOSPlatform("windows")]
    private static FileSecurity OwnerFileSecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(OwnerRule(InheritanceFlags.None));
        return security;
    }

    public static void EnsureDirectory(string path, bool restrictExisting = false)
    {
        var exists = Directory.Exists(path);
        if (exists && !restrictExisting)
            return;

        if (!exists && Path.GetDirectoryName(path) is { Length: > 0 } parent && !Directory.Exists(parent))
            EnsureDirectory(parent);

        if (OperatingSystem.IsWindows())
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(OwnerRule(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit));
            if (exists)
                new DirectoryInfo(path).SetAccessControl(security);
            else
                security.CreateDirectory(path);
        }
        else
        {
            if (!exists)
                Directory.CreateDirectory(path, OwnerOnly);
            File.SetUnixFileMode(path, OwnerOnly);
        }
    }

    public static FileStream Create(string path)
    {
        if (OperatingSystem.IsWindows())
            return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.FullControl,
                FileShare.None, 4096, FileOptions.None, OwnerFileSecurity());

        return new FileStream(path, new FileStreamOptions
        {
            Access = FileAccess.Write,
            Mode = FileMode.CreateNew,
            Share = FileShare.None,
            UnixCreateMode = ReadWrite
        });
    }

    private static bool IsExecutable(string path) =>
        !OperatingSystem.IsWindows() && File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute);

    public static void Restrict(string path, bool executable)
    {
        if (OperatingSystem.IsWindows())
            new FileInfo(path).SetAccessControl(OwnerFileSecurity());
        else
            File.SetUnixFileMode(path, executable ? OwnerOnly : ReadWrite);
    }

    public static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Symbolic links and junctions are not allowed: '{path}'.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    public static string ResolvePath(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative))
            throw new InvalidDataException("Expected a relative file path in the profile.");

        var path = root;
        foreach (var part in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]))
        {
            if (part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("Invalid relative file path in the profile.");
            path = Path.Combine(path, part);
            RejectLink(path);
        }
        return path;
    }

    public static SecretFile Describe(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return new SecretFile(relative, IsExecutable(path), () => File.OpenRead(ResolvePath(root, relative)));
    }

    public static void Restore(SecretFile file, string destination, bool overwrite = true)
    {
        var directory = Path.GetDirectoryName(destination)!;
        EnsureDirectory(directory);
        var temporary = Path.Combine(directory, $".amba-sm-{Guid.NewGuid():N}.tmp");
        using var input = file.OpenRead();
        var output = Create(temporary);
        try
        {
            using (output)
                input.CopyTo(output);
            Restrict(temporary, file.Executable);
            File.Move(temporary, destination, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
