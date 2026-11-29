using System.Diagnostics;
using Lens.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lens.Core;

/// <summary>
/// Default <see cref="ILensRecorder"/>: enforces the environment/enabled gate, applies the shared
/// <see cref="IRedactionPipeline"/> to <see cref="LensEntry.Data"/>, and stores entries in the configured backend.
/// </summary>
public sealed class LensRecorder : ILensRecorder
{
    private readonly ILensStorageBackend _backend;
    private readonly IRedactionPipeline _redaction;
    private readonly IOptionsMonitor<LensOptions> _options;
    private readonly bool _environmentAllowed;

    /// <summary>Creates the recorder.</summary>
    public LensRecorder(IOptionsMonitor<LensOptions> options, IRedactionPipeline redaction, IServiceProvider services)
    {
        _options = options;
        _redaction = redaction;
        _backend = options.CurrentValue.Storage.CreateBackend();
        _environmentAllowed = IsEnvironmentAllowed(services.GetService<IHostEnvironment>(), options.CurrentValue.Environments);
    }

    /// <inheritdoc />
    public bool IsActive => _environmentAllowed && _options.CurrentValue.IsEnabled;

    /// <inheritdoc />
    public event Action<LensEntry>? EntryRecorded;

    /// <inheritdoc />
    public void Record(LensEntry entry)
    {
        if (entry is null || !IsActive)
            return;

        try
        {
            var redacted = entry with { Data = RedactData(entry.Data) };
            _backend.Add(redacted);
            RaiseRecorded(redacted);
        }
        catch (Exception ex)
        {
            // Diagnostics must never break the host application.
            Trace.WriteLine($"Lens: failed to record entry for module '{entry.Module}': {ex}");
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<LensEntry> Query(string? module = null, int skip = 0, int take = 100) =>
        _backend.Query(module, Math.Max(0, skip), Math.Clamp(take, 0, 10_000));

    /// <inheritdoc />
    public LensEntry? GetById(Guid id) => _backend.GetById(id);

    /// <inheritdoc />
    public int Count(string? module = null) => _backend.Count(module);

    /// <inheritdoc />
    public void Clear(string? module = null) => _backend.Clear(module);

    internal static bool IsEnvironmentAllowed(IHostEnvironment? environment, IReadOnlyList<string> allowed)
    {
        if (allowed.Any(e => e == "*"))
            return true;

        // Safe default: without a known environment, stay silent.
        return environment is not null && EnvironmentGuard.IsAllowed(environment, allowed);
    }

    private Dictionary<string, string?> RedactData(IDictionary<string, string?> data)
    {
        var result = new Dictionary<string, string?>(data.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in data)
            result[key] = _redaction.Redact(key, value);
        return result;
    }

    private void RaiseRecorded(LensEntry entry)
    {
        var handlers = EntryRecorded;
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action<LensEntry>>())
        {
            try
            {
                handler(entry);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Lens: EntryRecorded handler failed: {ex}");
            }
        }
    }
}
