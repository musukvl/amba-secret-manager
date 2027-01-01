namespace Amba.SecretManager.SecretStorage;

internal static class ProfileName
{
    public const string WorkPrefix = ".amba-sm-";

    public static void Validate(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile.EndsWith('.') || profile.EndsWith(' ') ||
            profile.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || profile.Any(char.IsControl) ||
            profile.StartsWith(WorkPrefix, StringComparison.OrdinalIgnoreCase) || IsDeviceName(profile))
            throw new ArgumentException("Invalid profile name. Use a single directory name.");
    }

    private static bool IsDeviceName(string profile)
    {
        var name = profile.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
               name.Length == 4 && (name[..3] is "COM" or "LPT") && "123456789¹²³".Contains(name[3]);
    }
}
