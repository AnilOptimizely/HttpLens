using System.Text.Json.Serialization;

namespace Lens.Abstractions;

/// <summary>Severity of a recorded <see cref="LensEntry"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LensSeverity>))]
public enum LensSeverity
{
    /// <summary>Normal diagnostic event.</summary>
    Info,

    /// <summary>Something looks wrong but did not fail (e.g. 4xx, expiring token).</summary>
    Warning,

    /// <summary>A failure (e.g. 5xx, exception, invalid token).</summary>
    Error
}

/// <summary>
/// Common envelope written by every Lens module to the shared <see cref="ILensRecorder"/>.
/// Used for the unified dashboard, exporters, and <c>.lens</c> files.
/// </summary>
public sealed record LensEntry
{
    /// <summary>Creates a new entry.</summary>
    /// <param name="module">Module id that produced the entry (e.g. <c>"http"</c>, <c>"jwt"</c>).</param>
    /// <param name="kind">Module-specific event kind (e.g. <c>"request"</c>, <c>"token"</c>).</param>
    /// <param name="summary">One-line human readable summary.</param>
    [JsonConstructor]
    public LensEntry(string module, string kind, string summary)
    {
        Module = string.IsNullOrWhiteSpace(module) ? throw new ArgumentException("Module is required.", nameof(module)) : module;
        Kind = kind ?? throw new ArgumentNullException(nameof(kind));
        Summary = summary ?? throw new ArgumentNullException(nameof(summary));
    }

    /// <summary>Unique entry id.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Module id that produced the entry.</summary>
    public string Module { get; init; }

    /// <summary>Module-specific event kind.</summary>
    public string Kind { get; init; }

    /// <summary>One-line human readable summary.</summary>
    public string Summary { get; init; }

    /// <summary>When the event happened (UTC).</summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Optional duration of the event.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Optional correlation id, typically the W3C trace id, used to link entries across modules.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>Entry severity.</summary>
    public LensSeverity Severity { get; init; } = LensSeverity.Info;

    /// <summary>
    /// Flat key/value data shown in dashboards and exporters.
    /// Values whose key is sensitive are redacted by the recorder before storage.
    /// </summary>
    public IDictionary<string, string?> Data { get; init; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional structured, module-specific payload (serialized as JSON by exporters and persistent stores).
    /// Modules are responsible for redacting payloads with <see cref="IRedactionPipeline"/> before recording.
    /// </summary>
    public object? Payload { get; init; }
}
