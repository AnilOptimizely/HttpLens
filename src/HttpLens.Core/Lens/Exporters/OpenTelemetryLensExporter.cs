using System.Diagnostics;
using System.Diagnostics.Metrics;
using Lens.Abstractions;

namespace Lens.Core.Exporters;

/// <summary>
/// Publishes entries through <see cref="ActivitySource"/> and <see cref="Meter"/> named <see cref="SourceName"/>,
/// so any OpenTelemetry pipeline that listens to <c>"Lens"</c> receives them. No OpenTelemetry package dependency is required.
/// </summary>
public sealed class OpenTelemetryLensExporter : ILensExporter
{
    /// <summary>ActivitySource and Meter name.</summary>
    public const string SourceName = "Lens";

    private static readonly ActivitySource Source = new(SourceName);
    private static readonly Meter Meter = new(SourceName);
    private static readonly Counter<long> EntryCounter = Meter.CreateCounter<long>("lens.entries", description: "Lens entries recorded.");
    private static readonly Histogram<double> DurationHistogram = Meter.CreateHistogram<double>("lens.entry.duration", unit: "ms", description: "Duration of Lens entries.");

    /// <inheritdoc />
    public string Name => "opentelemetry";

    /// <inheritdoc />
    public Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken)
    {
        foreach (var entry in entries)
        {
            var tags = new TagList
            {
                { "lens.module", entry.Module },
                { "lens.kind", entry.Kind },
                { "lens.severity", entry.Severity.ToString() }
            };
            EntryCounter.Add(1, tags);
            if (entry.Duration is { } duration)
                DurationHistogram.Record(duration.TotalMilliseconds, tags);

            EmitActivity(entry);
        }

        return Task.CompletedTask;
    }

    private static void EmitActivity(LensEntry entry)
    {
        if (!Source.HasListeners())
            return;

        var links = TryGetTraceId(entry.CorrelationId) is { } traceId
            ? new[] { new ActivityLink(new ActivityContext(traceId, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)) }
            : null;

        using var activity = Source.StartActivity(
            $"lens.{entry.Module}.{entry.Kind}",
            ActivityKind.Internal,
            parentContext: default,
            tags: null,
            links: links,
            startTime: entry.Timestamp);
        if (activity is null)
            return;

        activity.SetTag("lens.module", entry.Module);
        activity.SetTag("lens.kind", entry.Kind);
        activity.SetTag("lens.summary", entry.Summary);
        activity.SetTag("lens.correlation_id", entry.CorrelationId);
        foreach (var (key, value) in entry.Data)
            activity.SetTag($"lens.data.{key}", value);
        if (entry.Severity == LensSeverity.Error)
            activity.SetStatus(ActivityStatusCode.Error);
        activity.SetEndTime((entry.Timestamp + (entry.Duration ?? TimeSpan.Zero)).UtcDateTime);
    }

    private static ActivityTraceId? TryGetTraceId(string? value)
    {
        if (value is not { Length: 32 } || !value.All(Uri.IsHexDigit))
            return null;
        return ActivityTraceId.CreateFromString(value.AsSpan());
    }
}
