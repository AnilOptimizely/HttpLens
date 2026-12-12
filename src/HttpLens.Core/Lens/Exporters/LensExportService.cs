using System.Diagnostics;
using System.Threading.Channels;
using Lens.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lens.Core.Exporters;

/// <summary>
/// Moves recorded entries to every registered <see cref="ILensExporter"/> on a bounded background queue,
/// so exporters never block or throw into the application path.
/// </summary>
internal sealed class LensExportService : BackgroundService
{
    private const int MaxBatchSize = 100;
    private readonly ILensRecorder _recorder;
    private readonly ILensExporter[] _exporters;
    private readonly Channel<LensEntry> _queue;
    private long _dropped;

    public LensExportService(ILensRecorder recorder, IEnumerable<ILensExporter> exporters, IOptions<LensOptions> options)
    {
        _recorder = recorder;
        _exporters = exporters.ToArray();
        _queue = Channel.CreateBounded<LensEntry>(new BoundedChannelOptions(Math.Max(1, options.Value.ExportQueueCapacity))
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true
        });
    }

    /// <summary>Entries dropped because the export queue was full.</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (_exporters.Length > 0)
            _recorder.EntryRecorded += Enqueue;
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _recorder.EntryRecorded -= Enqueue;
        _queue.Writer.TryComplete();
        await base.StopAsync(cancellationToken);

        // On .NET 10+ ExecuteAsync is started via Task.Run with the stopping token, so a stop that
        // arrives before it is scheduled cancels it without running; drain here so nothing queued is lost.
        if (_exporters.Length > 0 && (ExecuteTask is null || ExecuteTask.IsCanceled))
            await DrainAsync(new List<LensEntry>(MaxBatchSize));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_exporters.Length == 0)
            return;

        // Runs until StopAsync completes the writer and the queue is drained. Exporters are not passed
        // the stopping token, so an in-flight batch is never abandoned (or half-written) at shutdown;
        // the host's shutdown timeout still bounds how long StopAsync waits.
        var batch = new List<LensEntry>(MaxBatchSize);
        while (await _queue.Reader.WaitToReadAsync(CancellationToken.None))
            await DrainAsync(batch);
    }

    private async Task DrainAsync(List<LensEntry> batch)
    {
        while (true)
        {
            batch.Clear();
            while (batch.Count < MaxBatchSize && _queue.Reader.TryRead(out var entry))
                batch.Add(entry);

            if (batch.Count == 0)
                return;

            var snapshot = batch.ToArray();
            foreach (var exporter in _exporters)
            {
                try
                {
                    await exporter.ExportAsync(snapshot, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Lens: exporter '{exporter.Name}' failed: {ex.Message}");
                }
            }
        }
    }

    private void Enqueue(LensEntry entry)
    {
        if (!_queue.Writer.TryWrite(entry))
            Interlocked.Increment(ref _dropped);
    }
}
