namespace Lens.Core;

/// <summary>Selects the storage backend for the shared Lens recorder.</summary>
public sealed class LensStorage
{
    private LensStorage(LensStorageKind kind, int maxEntries, string? path)
    {
        if (maxEntries <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxEntries), "maxEntries must be positive.");

        Kind = kind;
        MaxEntries = maxEntries;
        Path = path;
    }

    /// <summary>The backend kind.</summary>
    public LensStorageKind Kind { get; }

    /// <summary>Maximum entries kept <b>per module</b>; the oldest entries are evicted first.</summary>
    public int MaxEntries { get; }

    /// <summary>Database path for <see cref="LensStorageKind.Sqlite"/>.</summary>
    public string? Path { get; }

    /// <summary>In-memory ring buffer (default).</summary>
    /// <param name="maxEntries">Maximum entries kept per module.</param>
    public static LensStorage InMemory(int maxEntries = 1000) => new(LensStorageKind.InMemory, maxEntries, null);

    /// <summary>SQLite-backed store that survives restarts.</summary>
    /// <param name="path">Database file path.</param>
    /// <param name="maxEntries">Maximum entries kept per module.</param>
    public static LensStorage Sqlite(string path = "lens.db", int maxEntries = 10_000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new(LensStorageKind.Sqlite, maxEntries, path);
    }

    internal ILensStorageBackend CreateBackend() => Kind switch
    {
        LensStorageKind.Sqlite => new SqliteLensStorage(Path!, MaxEntries),
        _ => new InMemoryLensStorage(MaxEntries)
    };
}

/// <summary>Storage backend kinds.</summary>
public enum LensStorageKind
{
    /// <summary>In-memory ring buffer.</summary>
    InMemory,

    /// <summary>SQLite database.</summary>
    Sqlite
}
