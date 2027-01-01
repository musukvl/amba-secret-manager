using Amba.SecretManager.SecretStorage;
using Spectre.Console.Testing;

namespace Amba.SecretManager.Tests;

public sealed class SqlCipherProfileStorageTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AmbaSqlCipher_");

    [SqlCipherFact]
    public void Tree_MatchesDirectoryOutputRegardlessOfInsertionOrder()
    {
        var project = _root.CreateSubdirectory("demo");
        var directory = new DirectoryProfileStorage(Path.Combine(_root.FullName, "profiles"));
        using var database = new SqlCipherProfileStorage(directory.LocalPath + ".db", "test password");
        SecretFile[] files =
        [
            new(Path.Combine("web", ".secrets", "[key]"), true, () => new MemoryStream([0, 1, 255])),
            new(".env", false, () => new MemoryStream("HIDDEN"u8.ToArray())),
            new(Path.Combine("api", "prod.env"), false, () => new MemoryStream())
        ];
        directory.Save("demo", files);
        database.Save("demo", files.Reverse().ToArray());

        var expected = Tree(directory);
        Assert.Contains("3 files", expected);
        Assert.Contains("9 bytes", expected);
        Assert.DoesNotContain("HIDDEN", expected);
        Assert.Equal(expected, Tree(database));
        Assert.Empty(project.GetFileSystemInfos());

        directory.Save("demo", []);
        database.Save("demo", []);
        Assert.Equal(Tree(directory), Tree(database));

        string Tree(IProfileStorage storage)
        {
            using var console = new TestConsole();
            Assert.Equal(0, Program.Run(["tree"], project, new StorageConfiguration(_root.FullName), console, storage));
            return console.Output;
        }
    }

    [SqlCipherFact]
    public void Save_RollsBackIfReadingASecretFails()
    {
        var path = Path.Combine(_root.FullName, "profiles.db");
        using var database = new SqlCipherProfileStorage(path, "test password");
        database.Save("demo", [new(".env", true, () => new MemoryStream([1, 2]))]);
        Assert.Throws<IOException>(() => database.Save("demo",
        [
            new(".env", false, () => new MemoryStream([3])),
            new("later.env", false, () => throw new IOException("Cannot read secret"))
        ]));

        var original = Assert.Single(database.Load("demo"));
        Assert.True(original.Executable);
        using var stream = original.OpenRead();
        Assert.Equal(1, stream.ReadByte());
        Assert.Equal(2, stream.ReadByte());
        Assert.Equal(-1, stream.ReadByte());
    }

    public void Dispose() => _root.Delete(true);
}

internal sealed class SqlCipherFactAttribute : FactAttribute
{
    public SqlCipherFactAttribute()
    {
        if (!Directory.Exists(Path.Combine(AppContext.BaseDirectory, "runtimes")))
            Skip = "Run scripts/build-sqlcipher.sh before building the tests.";
    }
}
