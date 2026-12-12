using System.Collections.Concurrent;
using HttpLens.Core.Configuration;
using HttpLens.Core.Models;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.Storage;

/// <summary>Thread-safe in-memory ring-buffer store backed by <see cref="ConcurrentQueue{T}"/>.</summary>
/// <param name="options">HttpLens configuration; reads <see cref="HttpLensOptions.MaxStoredRecords"/>.</param>
public sealed class InMemoryTrafficStore(IOptions<HttpLensOptions> options) : ITrafficStore
{
    private readonly ConcurrentQueue<HttpTrafficRecord> _queue = new();
    private readonly int _maxRecords = options.Value.MaxStoredRecords;
    private readonly object _evictionLock = new(); // Use a standard lock object

    /// <inheritdoc />
    public event Action<HttpTrafficRecord>? OnRecordAdded;

    /// <inheritdoc />
    public int Count => _queue.Count;

    /// <inheritdoc />
    public void Add(HttpTrafficRecord record)
    {
        _queue.Enqueue(record);

        // Ring-buffer eviction — keep under the cap.
        lock (_evictionLock)
        {
            while (_queue.Count > _maxRecords)
                _queue.TryDequeue(out _);
        }

        OnRecordAdded?.Invoke(record);
    }

    /// <inheritdoc />
    public event Action<HttpTrafficRecord>? OnRecordUpdated;

    /// <inheritdoc />
    public void Update(HttpTrafficRecord record)
    {
        // Records are held by reference, so the change is already visible; only notify if still stored.
        if (_queue.Contains(record))
            OnRecordUpdated?.Invoke(record);
    }

    /// <inheritdoc />
    public IReadOnlyList<HttpTrafficRecord> GetAll() => [.. _queue];

    /// <inheritdoc />
    public HttpTrafficRecord? GetById(Guid id) =>
        _queue.FirstOrDefault(r => r.Id == id);

    /// <inheritdoc />
    public IReadOnlyList<HttpTrafficRecord> GetByRetryGroupId(Guid groupId) =>
        [.. _queue.Where(r => r.RetryGroupId == groupId)];

    /// <inheritdoc />
    public void Clear()
    {
        while (_queue.TryDequeue(out _)) { }
    }
}
