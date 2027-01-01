using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Amba.SecretManager.SecretStorage;

internal sealed class SqlCipherProfileStorage : IProfileStorage, IDisposable
{
    private readonly string _password;
    private SqliteConnection? _connection;
    private SqliteTransaction? _snapshot;
    public string LocalPath { get; }

    public SqlCipherProfileStorage(string path, string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Run 'amba-sm init --provider sqlcipher' for a new database, restore the original config or set SM_PASSWORD.");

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
        {
            PrivateFiles.EnsureDirectory(Path.GetDirectoryName(LocalPath)!);
            PrivateFiles.Create(LocalPath).Dispose();
        }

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
            throw new InvalidOperationException("Cannot open the encrypted database. Check the configured password, SM_PASSWORD and database integrity.");
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    internal SqlCipherProfileStorage CreateBackupStore(string path) => new(path, _password);

    internal void BeginSnapshot()
    {
        if (File.Exists(LocalPath))
            _snapshot = Open().BeginTransaction(deferred: true);
    }

    public void CreateProfile(string profile)
    {
        ProfileName.Validate(profile);
        SaveProfiles([profile], _ => [], overwrite: false);
    }

    public void Save(string profile, IReadOnlyList<SecretFile> files)
    {
        ProfileName.Validate(profile);
        SaveProfiles([profile], _ => files, overwrite: true);
    }

    internal void Import(string[] profiles, Func<string, IReadOnlyList<SecretFile>> load, bool overwrite)
    {
        if (File.Exists(LocalPath))
        {
            SaveProfiles(profiles, load, overwrite);
            return;
        }

        PrivateFiles.RejectLink(LocalPath);
        foreach (var suffix in new[] { "-journal", "-wal", "-shm" })
        {
            if (Path.Exists(LocalPath + suffix))
                throw new IOException($"Unexpected database sidecar file: '{LocalPath + suffix}'.");
        }
        var staging = Path.Combine(Path.GetDirectoryName(LocalPath)!, $"{ProfileName.WorkPrefix}import-{Guid.NewGuid():N}.db");
        try
        {
            using (var database = new SqlCipherProfileStorage(staging, _password))
                database.SaveProfiles(profiles, load, overwrite);
            File.Move(staging, LocalPath);
        }
        finally
        {
            if (File.Exists(staging))
                File.Delete(staging);
        }
    }

    private void SaveProfiles(string[] profiles, Func<string, IReadOnlyList<SecretFile>> load, bool overwrite)
    {
        var db = Open(create: true);
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        EnsureSchema(command);

        foreach (var profile in profiles)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$profile", profile);
            command.CommandText = "INSERT OR IGNORE INTO profiles VALUES ($profile)";
            if (command.ExecuteNonQuery() == 0 && !overwrite)
                throw new InvalidOperationException($"Profile '{profile}' already exists. Use --force to replace it.");
            command.CommandText = "DELETE FROM files WHERE profile = $profile";
            command.ExecuteNonQuery();
            WriteFiles(command, load(profile));
        }
        transaction.Commit();
    }

    private static void EnsureSchema(SqliteCommand command)
    {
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
            """;
        command.ExecuteNonQuery();
    }

    private static void WriteFiles(SqliteCommand command, IReadOnlyList<SecretFile> files)
    {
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
            using var blob = new SqliteBlob(command.Connection!, "files", "content", id);
            input.CopyTo(blob);
            if (blob.Position != blob.Length)
                throw new IOException("Secret file changed while saving.");
        }
    }

    public bool Exists(string profile)
    {
        ProfileName.Validate(profile);
        if (!File.Exists(LocalPath))
            return false;
        using var command = Open().CreateCommand();
        command.Transaction = _snapshot;
        command.CommandText = "SELECT 1 FROM profiles WHERE name = $profile";
        command.Parameters.AddWithValue("$profile", profile);
        return command.ExecuteScalar() != null;
    }

    public IEnumerable<string> ListProfiles()
    {
        if (!File.Exists(LocalPath))
            yield break;
        using var command = Open().CreateCommand();
        command.Transaction = _snapshot;
        command.CommandText = "SELECT name FROM profiles";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return reader.GetString(0);
    }

    public byte[]? ReadFile(string profile, string path)
    {
        ProfileName.Validate(profile);
        if (!File.Exists(LocalPath))
            return null;

        using var command = Open().CreateCommand();
        command.Transaction = _snapshot;
        command.CommandText = "SELECT content FROM files WHERE profile = $profile AND path = $path";
        command.Parameters.AddWithValue("$profile", profile);
        command.Parameters.AddWithValue("$path", path);
        return command.ExecuteScalar() as byte[];
    }

    public void WriteFile(string profile, string path, byte[]? original, byte[] replacement)
    {
        ProfileName.Validate(profile);
        var db = Open(create: original is null);
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (original is null)
            EnsureSchema(command);

        command.Parameters.AddWithValue("$profile", profile);
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$replacement", replacement);
        if (original is null)
        {
            command.CommandText = "INSERT OR IGNORE INTO profiles VALUES ($profile)";
            command.ExecuteNonQuery();
            command.CommandText = """
                INSERT INTO files (profile, path, executable, content)
                VALUES ($profile, $path, 0, $replacement)
                """;
        }
        else
        {
            command.CommandText = """
                UPDATE files SET content = $replacement
                WHERE profile = $profile AND path = $path AND content = $original
                """;
            command.Parameters.AddWithValue("$original", original);
        }
        if (command.ExecuteNonQuery() != 1)
            throw new IOException("The stored file changed. Retry the edit.");
        transaction.Commit();
    }

    public IReadOnlyList<ProfileEntry> Describe(string profile)
    {
        ProfileName.Validate(profile);
        using var command = Open().CreateCommand();
        command.Transaction = _snapshot;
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
        command.Transaction = _snapshot;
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

    public void Dispose()
    {
        _snapshot?.Dispose();
        _connection?.Dispose();
    }
}
