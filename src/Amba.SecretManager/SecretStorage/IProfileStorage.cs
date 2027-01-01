namespace Amba.SecretManager.SecretStorage;

public interface IProfileStorage
{
    // Local stores expose their file or directory so a project cannot overlap it.
    string? LocalPath => null;

    // Consume the streams before returning. A failed copy must preserve the previous profile.
    void Save(string profile, IReadOnlyList<SecretFile> files);
    IReadOnlyList<SecretFile> Load(string profile);
    IReadOnlyList<ProfileEntry> Describe(string profile);
    bool Exists(string profile);
    IEnumerable<string> ListProfiles();
}

public sealed record ProfileEntry(string RelativePath, long Length);

// Each call to OpenRead returns a new stream owned by the caller.
public sealed record SecretFile(string RelativePath, bool Executable, Func<Stream> OpenRead);
