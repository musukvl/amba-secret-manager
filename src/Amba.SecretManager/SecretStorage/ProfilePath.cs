namespace Amba.SecretManager.SecretStorage;

internal readonly record struct ProfilePath(string Profile, string Path)
{
    public static ProfilePath Parse(string address)
    {
        var parts = address.Split('/');
        ProfileName.Validate(parts[0]);
        foreach (var part in parts.Skip(1))
        {
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || part.Any(char.IsControl))
                throw new ArgumentException("Expected a relative path inside a profile.");
        }
        return new ProfilePath(parts[0], parts.Length == 1 ? "" : address[(parts[0].Length + 1)..]);
    }

    public static (ProfilePath File, string Key) ParseKey(string address)
    {
        if (address.Split(':') is not [var file, var key] || !EnvFile.KeyPattern().IsMatch(key))
            throw new ArgumentException("Expected profile/path.env:KEY.");
        var path = Parse(file);
        if (!IsEnv(path.Path))
            throw new ArgumentException("Expected profile/path.env:KEY.");
        return (path, key);
    }

    public static bool IsEnv(string path) =>
        path.EndsWith(".env", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
