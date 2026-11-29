using System.Globalization;
using System.Text.Json;
using Lens.Abstractions;
using Microsoft.Data.Sqlite;

namespace Lens.Core;

internal interface ILensStorageBackend
{
    void Add(LensEntry entry);
    IReadOnlyList<LensEntry> Query(string? module, int skip, int take);
    LensEntry? GetById(Guid id);
    int Count(string? module);
    void Clear(string? module);
}

/// <summary>Per-module ring buffers so a noisy module cannot evict another module's entries.</summary>
internal sealed class InMemoryLensStorage(int maxEntriesPerModule) : ILensStorageBackend
{
    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedList<LensEntry>> _modules = new(StringComparer.OrdinalIgnoreCase);

    public void Add(LensEntry entry)
    {
        lock (_sync)
        {
            if (!_modules.TryGetValue(entry.Module, out var list))
                _modules[entry.Module] = list = new LinkedList<LensEntry>();

            list.AddFirst(entry);
            while (list.Count > maxEntriesPerModule)
                list.RemoveLast();
        }
    }

    public IReadOnlyList<LensEntry> Query(string? module, int skip, int take)
    {
        lock (_sync)
        {
            IEnumerable<LensEntry> source = module is null
                ? _modules.Values.SelectMany(l => l).OrderByDescending(e => e.Timestamp)
                : _modules.TryGetValue(module, out var list) ? list : [];
            return [.. source.Skip(skip).Take(take)];
        }
    }

    public LensEntry? GetById(Guid id)
    {
        lock (_sync)
            return _modules.Values.SelectMany(l => l).FirstOrDefault(e => e.Id == id);
    }

    public int Count(string? module)
    {
        lock (_sync)
        {
            return module is null
                ? _modules.Values.Sum(l => l.Count)
                : _modules.TryGetValue(module, out var list) ? list.Count : 0;
        }
    }

    public void Clear(string? module)
    {
        lock (_sync)
        {
            if (module is null)
                _modules.Clear();
            else
                _modules.Remove(module);
        }
    }
}

internal sealed class SqliteLensStorage : ILensStorageBackend
{
    private readonly object _sync = new();
    private readonly string _connectionString;
    private readonly int _maxEntriesPerModule;
    private bool _initialized;

    public SqliteLensStorage(string path, int maxEntriesPerModule)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        _maxEntriesPerModule = maxEntriesPerModule;
    }

    public void Add(LensEntry entry)
    {
        lock (_sync)
        {
            using var connection = Open();
            using (var insert = connection.CreateCommand())
            {
                insert.CommandText =
                    """
                    INSERT OR REPLACE INTO LensEntries (Id, Module, Timestamp, Json)
                    VALUES (@Id, @Module, @Timestamp, @Json);
                    """;
                insert.Parameters.AddWithValue("@Id", entry.Id.ToString("D"));
                insert.Parameters.AddWithValue("@Module", entry.Module);
                insert.Parameters.AddWithValue("@Timestamp", entry.Timestamp.UtcTicks);
                insert.Parameters.AddWithValue("@Json", LensFile.SerializeEntry(entry));
                insert.ExecuteNonQuery();
            }

            using var evict = connection.CreateCommand();
            evict.CommandText =
                """
                DELETE FROM LensEntries WHERE Module = @Module AND Id IN (
                    SELECT Id FROM LensEntries WHERE Module = @Module
                    ORDER BY Timestamp DESC LIMIT -1 OFFSET @Max);
                """;
            evict.Parameters.AddWithValue("@Module", entry.Module);
            evict.Parameters.AddWithValue("@Max", _maxEntriesPerModule);
            evict.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<LensEntry> Query(string? module, int skip, int take)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = module is null
                ? "SELECT Json FROM LensEntries ORDER BY Timestamp DESC LIMIT @Take OFFSET @Skip;"
                : "SELECT Json FROM LensEntries WHERE Module = @Module ORDER BY Timestamp DESC LIMIT @Take OFFSET @Skip;";
            if (module is not null)
                command.Parameters.AddWithValue("@Module", module);
            command.Parameters.AddWithValue("@Take", take);
            command.Parameters.AddWithValue("@Skip", skip);

            var result = new List<LensEntry>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var entry = LensFile.DeserializeEntry(reader.GetString(0));
                if (entry is not null)
                    result.Add(entry);
            }

            return result;
        }
    }

    public LensEntry? GetById(Guid id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Json FROM LensEntries WHERE Id = @Id LIMIT 1;";
            command.Parameters.AddWithValue("@Id", id.ToString("D"));
            return command.ExecuteScalar() is string json ? LensFile.DeserializeEntry(json) : null;
        }
    }

    public int Count(string? module)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = module is null
                ? "SELECT COUNT(*) FROM LensEntries;"
                : "SELECT COUNT(*) FROM LensEntries WHERE Module = @Module;";
            if (module is not null)
                command.Parameters.AddWithValue("@Module", module);
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    public void Clear(string? module)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = module is null
                ? "DELETE FROM LensEntries;"
                : "DELETE FROM LensEntries WHERE Module = @Module;";
            if (module is not null)
                command.Parameters.AddWithValue("@Module", module);
            command.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        if (!_initialized)
        {
            using var create = connection.CreateCommand();
            create.CommandText =
                """
                CREATE TABLE IF NOT EXISTS LensEntries (
                    Id TEXT PRIMARY KEY,
                    Module TEXT NOT NULL,
                    Timestamp INTEGER NOT NULL,
                    Json TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_LensEntries_Module_Timestamp ON LensEntries(Module, Timestamp);
                """;
            create.ExecuteNonQuery();
            _initialized = true;
        }

        return connection;
    }
}
