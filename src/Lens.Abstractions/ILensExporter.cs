namespace Lens.Abstractions;

/// <summary>
/// Sink that receives batches of recorded entries (console, JSON file, OpenTelemetry, Seq, …).
/// Exporters run on a background queue; exceptions are caught and never reach the application.
/// </summary>
public interface ILensExporter
{
    /// <summary>Exporter name used in diagnostics.</summary>
    string Name { get; }

    /// <summary>Exports a batch of already-redacted entries.</summary>
    Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken);
}
