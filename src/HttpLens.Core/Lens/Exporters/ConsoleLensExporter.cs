using System.Globalization;
using Lens.Abstractions;

namespace Lens.Core.Exporters;

/// <summary>Writes one line per entry, e.g. <c>[lens] 12:00:01 http/request Info GET https://… → 200 (12 ms)</c>.</summary>
public sealed class ConsoleLensExporter(TextWriter? writer = null) : ILensExporter
{
    /// <inheritdoc />
    public string Name => "console";

    /// <inheritdoc />
    public async Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken)
    {
        var output = writer ?? Console.Out;
        foreach (var entry in entries)
            await output.WriteLineAsync(Format(entry).AsMemory(), cancellationToken);
        await output.FlushAsync(cancellationToken);
    }

    internal static string Format(LensEntry entry)
    {
        var duration = entry.Duration is { } d ? $" ({d.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms)" : string.Empty;
        return $"[lens] {entry.Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {entry.Module}/{entry.Kind} {entry.Severity} {entry.Summary}{duration}";
    }
}
