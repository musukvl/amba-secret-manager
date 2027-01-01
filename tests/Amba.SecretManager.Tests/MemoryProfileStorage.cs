using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

internal sealed class MemoryProfileStorage : IProfileStorage
{
    private readonly Dictionary<string, SecretFile[]> _profiles = [];

    public void CreateProfile(string profile) => _profiles.Add(profile, []);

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

    public byte[]? ReadFile(string profile, string path)
    {
        var file = _profiles.GetValueOrDefault(profile)?.SingleOrDefault(f => f.RelativePath.Replace(Path.DirectorySeparatorChar, '/') == path);
        if (file is null)
            return null;
        using var input = file.OpenRead();
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void WriteFile(string profile, string path, byte[]? original, byte[] replacement)
    {
        var files = _profiles.GetValueOrDefault(profile, []).ToList();
        var index = files.FindIndex(file => file.RelativePath.Replace(Path.DirectorySeparatorChar, '/') == path);
        var file = new SecretFile(path, index >= 0 && files[index].Executable, () => new MemoryStream(replacement, writable: false));
        if (index >= 0)
            files[index] = file;
        else
            files.Add(file);
        Save(profile, files);
    }

    public bool Exists(string profile) => _profiles.ContainsKey(profile);

    public IReadOnlyList<ProfileEntry> Describe(string profile) =>
        Load(profile).Select(file =>
        {
            using var stream = file.OpenRead();
            return new ProfileEntry(file.RelativePath, stream.Length);
        }).ToArray();

    public IEnumerable<string> ListProfiles() => _profiles.Keys;
}
