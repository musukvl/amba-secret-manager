using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

internal sealed class MemoryProfileStorage : IProfileStorage
{
    private readonly Dictionary<string, SecretFile[]> _profiles = [];

    public void Save(string profile, IReadOnlyList<SecretFile> files)
    {
        _profiles[profile] = files.Select(file =>
        {
            using var input = file.OpenRead();
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var contents = buffer.ToArray();
            return file with { OpenRead = () => new MemoryStream(contents, writable: false) };
        }).ToArray();
    }

    public IReadOnlyList<SecretFile> Load(string profile) =>
        _profiles.TryGetValue(profile, out var files) ? files : throw new DirectoryNotFoundException("Profile not found");

    public bool Exists(string profile) => _profiles.ContainsKey(profile);

    public IReadOnlyList<ProfileEntry> Describe(string profile) =>
        Load(profile).Select(file =>
        {
            using var stream = file.OpenRead();
            return new ProfileEntry(file.RelativePath, stream.Length);
        }).ToArray();

    public IEnumerable<string> ListProfiles() => _profiles.Keys;
}
