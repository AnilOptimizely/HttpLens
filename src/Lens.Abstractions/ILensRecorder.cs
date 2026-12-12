namespace Lens.Abstractions;

/// <summary>
/// Shared store that every Lens module writes to. Provided by the Lens host (<c>AddLens()</c> in HttpLens.Core).
/// Modules should resolve it optionally and keep working when no host is registered.
/// </summary>
public interface ILensRecorder
{
    /// <summary>
    /// Whether recording is active (host enabled and the current environment is allowed).
    /// When <see langword="false"/>, <see cref="Record"/> is a no-op.
    /// </summary>
    bool IsActive { get; }

    /// <summary>Raised after an entry has been stored. Handlers must not throw.</summary>
    event Action<LensEntry>? EntryRecorded;

    /// <summary>Redacts and stores an entry. Never throws for diagnostics failures.</summary>
    void Record(LensEntry entry);

    /// <summary>Returns entries newest first, optionally filtered by module.</summary>
    IReadOnlyList<LensEntry> Query(string? module = null, int skip = 0, int take = 100);

    /// <summary>Looks up a single entry.</summary>
    LensEntry? GetById(Guid id);

    /// <summary>Number of stored entries, optionally filtered by module.</summary>
    int Count(string? module = null);

    /// <summary>Removes stored entries, optionally only for one module.</summary>
    void Clear(string? module = null);
}
