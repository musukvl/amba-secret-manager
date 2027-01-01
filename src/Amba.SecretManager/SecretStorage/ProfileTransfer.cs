namespace Amba.SecretManager.SecretStorage;

internal static class ProfileTransfer
{
    public static string[] GetProfiles(IProfileStorage source)
    {
        if (source is SqlCipherProfileStorage database)
            database.BeginSnapshot();

        var profiles = source.ListProfiles().Order(StringComparer.Ordinal).ToArray();
        if (profiles.Length == 0)
            throw new InvalidOperationException("No profiles saved in the source provider.");

        foreach (var name in profiles)
            ProfileName.Validate(name);
        return profiles;
    }

    public static void Copy(IProfileStorage source, IProfileStorage destination, string[] profiles, bool overwrite = false)
    {
        foreach (var name in profiles)
        {
            if (destination.Exists(name) && !overwrite)
                throw new InvalidOperationException($"Profile '{name}' already exists. Use --force to replace it.");
        }

        if (destination is SqlCipherProfileStorage database)
            database.Import(profiles, source.ReadProfile, overwrite);
        else if (destination is DirectoryProfileStorage directory)
            directory.Import(profiles, source.ReadProfile, overwrite);
        else
            throw new NotSupportedException("Unsupported destination provider.");
    }
}
