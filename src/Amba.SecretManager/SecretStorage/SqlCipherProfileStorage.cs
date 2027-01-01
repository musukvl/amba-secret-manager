using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Amba.SecretManager.SecretStorage;

internal sealed class SqlCipherProfileStorage : IProfileStorage, IDisposable
{
    private readonly string _password;
    private SqliteConnection? _connection;
    public string LocalPath { get; }

    public SqlCipherProfileStorage(string path, string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set SM_PASSWORD to use the SQLCipher provider.");

        LocalPath = Path.GetFullPath(path);
        _password = password;
    }

    private static readonly Lazy<SQLite3Provider_sqlcipher> Provider = new(() =>
    {
        var name = OperatingSystem.IsWindows() ? "sqlcipher.dll" :
            OperatingSystem.IsMacOS() ? "libsqlcipher.dylib" : "libsqlcipher.so";
        var path = Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", name);
        if (!NativeLibrary.TryLoad(path, out var library))
            throw new InvalidOperationException($"Bundled SQLCipher unavailable for {RuntimeInformation.RuntimeIdentifier}.");

        var provider = new SQLite3Provider_sqlcipher();
        NativeLibrary.SetDllImportResolver(provider.GetType().Assembly, (id, _, _) => id == "sqlcipher" ? library : 0);
        raw.SetProvider(provider);
        return provider;
    });

    private SqliteConnection Open(bool create = false)
    {
        if (_connection != null)
            return _connection;

        _ = Provider.Value;
        foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
            PrivateFiles.RejectLink(LocalPath + suffix);

        if (create && !File.Exists(LocalPath))
            PrivateFiles.Create(LocalPath).Dispose();

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = LocalPath,
            Password = _password,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA cipher_version";
            if (check.ExecuteScalar() is not string { Length: > 0 })
                throw new InvalidOperationException("SQLCipher encryption unavailable.");
            check.CommandText = "PRAGMA trusted_schema = OFF; SELECT count(*) FROM sqlite_schema";
            check.ExecuteScalar();
            return _connection = connection;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            connection.Dispose();
            throw new InvalidOperationException("Cannot open the encrypted database. Check SM_PASSWORD and database integrity.");
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void Save(string profile, IReadOnlyList<SecretFile> files)
    {
        ProfileName.Validate(profile);
        var db = Open(create: true);
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS profiles (name TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS files (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                profile TEXT NOT NULL,
                path TEXT NOT NULL,
                executable INTEGER NOT NULL,
                content BLOB NOT NULL,
                UNIQUE (profile, path)
            );
            INSERT OR IGNORE INTO profiles VALUES ($profile);
            DELETE FROM files WHERE profile = $profile;
            """;
        command.Parameters.AddWithValue("$profile", profile);
        command.ExecuteNonQuery();

        command.CommandText = """
            INSERT INTO files (profile, path, executable, content)
            VALUES ($profile, $path, $executable, zeroblob($length))
            RETURNING id
            """;
        var path = command.Parameters.Add("$path", SqliteType.Text);
        var executable = command.Parameters.Add("$executable", SqliteType.Integer);
        var length = command.Parameters.Add("$length", SqliteType.Integer);
        foreach (var file in files)
        {
            using var input = file.OpenRead();
            path.Value = file.RelativePath.Replace(Path.DirectorySeparatorChar, '/');
            executable.Value = file.Executable;
            length.Value = input.Length;
            var id = (long)command.ExecuteScalar()!;
            using var blob = new SqliteBlob(db, "files", "content", id);
            input.CopyTo(blob);
            if (blob.Position != blob.Length)
                throw new IOException("Secret file changed while saving.");
        }
        transaction.Commit();
    }

    public bool Exists(string profile)
    {
        ProfileName.Validate(profile);
        if (!File.Exists(LocalPath))
            return false;
        using var command = Open().CreateCommand();
        command.CommandText = "SELECT 1 FROM profiles WHERE name = $profile";
        command.Parameters.AddWithValue("$profile", profile);
        return command.ExecuteScalar() != null;
    }

    public IEnumerable<string> ListProfiles()
    {
        if (!File.Exists(LocalPath))
            yield break;
        using var command = Open().CreateCommand();
        command.CommandText = "SELECT name FROM profiles";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return reader.GetString(0);
    }

    public IReadOnlyList<ProfileEntry> Describe(string profile)
    {
        ProfileName.Validate(profile);
        using var command = Open().CreateCommand();
        command.CommandText = "SELECT path, length(content) FROM files WHERE profile = $profile";
        command.Parameters.AddWithValue("$profile", profile);
        using var reader = command.ExecuteReader();
        var entries = new List<ProfileEntry>();
        while (reader.Read())
            entries.Add(new ProfileEntry(reader.GetString(0), reader.GetInt64(1)));
        return entries;
    }

    public IReadOnlyList<SecretFile> Load(string profile)
    {
        if (!Exists(profile))
            throw new DirectoryNotFoundException("Profile not found");

        var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT id, path, executable FROM files WHERE profile = $profile";
        command.Parameters.AddWithValue("$profile", profile);
        using var reader = command.ExecuteReader();
        var files = new List<SecretFile>();
        while (reader.Read())
        {
            var id = reader.GetInt64(0);
            files.Add(new SecretFile(reader.GetString(1), reader.GetBoolean(2),
                () => new SqliteBlob(db, "files", "content", id, readOnly: true)));
        }
        return files;
    }

    public void Dispose() => _connection?.Dispose();
}
