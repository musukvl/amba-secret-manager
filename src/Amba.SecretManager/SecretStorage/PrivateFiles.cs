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

    public static bool IsExecutable(string path) =>
        !OperatingSystem.IsWindows() && File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute);

    public static void Restrict(string path, bool executable)
    {
        if (OperatingSystem.IsWindows())
            new FileInfo(path).SetAccessControl(OwnerFileSecurity());
        else
            File.SetUnixFileMode(path, executable ? OwnerOnly : ReadWrite);
    }

    public static void Restore(string source, string destination, bool executable)
    {
        var directory = Path.GetDirectoryName(destination)!;
        EnsureDirectory(directory);
        var temporary = Path.Combine(directory, $".amba-sm-{Guid.NewGuid():N}.tmp");
        using var input = File.OpenRead(source);
        var output = Create(temporary);
        try
        {
            using (output)
                input.CopyTo(output);
            Restrict(temporary, executable);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
