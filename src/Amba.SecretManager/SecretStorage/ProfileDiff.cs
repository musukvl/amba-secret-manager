namespace Amba.SecretManager.SecretStorage;

internal static class ProfileDiff
{
    public static IEnumerable<string> Compare(IEnumerable<SecretFile> saved, IEnumerable<SecretFile> local)
    {
        static string PathOf(SecretFile file) => file.RelativePath.Replace(Path.DirectorySeparatorChar, '/');
        var before = saved.ToDictionary(PathOf, StringComparer.Ordinal);
        var after = local.ToDictionary(PathOf, StringComparer.Ordinal);
        var changed = false;
        foreach (var path in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            if (!before.TryGetValue(path, out var oldFile))
                yield return $"+ {path}";
            else if (!after.TryGetValue(path, out var newFile))
                yield return $"- {path}";
            else
            {
                using var left = oldFile.OpenRead();
                using var right = newFile.OpenRead();
                if (ProfilePath.IsEnv(path))
                {
                    var original = ReadBytes(left);
                    var current = ReadBytes(right);
                    if (oldFile.Executable == newFile.Executable && original.AsSpan().SequenceEqual(current))
                        continue;

                    yield return $"~ {path}";
                    foreach (var key in ChangedKeys(original, current))
                        yield return $"  {key}";
                }
                else if (oldFile.Executable != newFile.Executable || !SameContents(left, right))
                    yield return $"~ {path}";
                else
                    continue;
            }
            changed = true;
        }

        if (!changed)
            yield return "No changes.";
        if (after.Count == 0)
            yield return "No local secrets. Saving an empty profile requires --force.";
    }

    private static byte[] ReadBytes(Stream stream)
    {
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static IEnumerable<string> ChangedKeys(byte[] original, byte[] current)
    {
        EnvFile before, after;
        try
        {
            before = new EnvFile(original);
            after = new EnvFile(current);
        }
        catch (InvalidDataException)
        {
            yield break;
        }

        foreach (var key in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            if (!before.Keys.Contains(key))
                yield return $"+ {key}";
            else if (!after.Keys.Contains(key))
                yield return $"- {key}";
            else if (before.Get(key) != after.Get(key))
                yield return $"~ {key}";
        }
    }

    private static bool SameContents(Stream left, Stream right)
    {
        if (left.Length != right.Length)
            return false;
        Span<byte> a = stackalloc byte[8192];
        Span<byte> b = stackalloc byte[8192];
        int count;
        while ((count = left.Read(a)) > 0)
        {
            right.ReadExactly(b[..count]);
            if (!a[..count].SequenceEqual(b[..count]))
                return false;
        }
        return right.ReadByte() == -1;
    }
}
