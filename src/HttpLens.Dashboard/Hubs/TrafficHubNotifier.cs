using HttpLens.Core.Models;
using HttpLens.Core.Storage;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HttpLens.Dashboard.Hubs;

/// <summary>
/// Broadcasts newly captured records (<c>RecordAdded</c>) and records whose bodies finished streaming
/// (<c>RecordUpdated</c>) to all connected SignalR clients.
/// </summary>
/// <param name="trafficStore">The traffic store to subscribe to.</param>
/// <param name="hubContext">SignalR hub context.</param>
/// <param name="logger">Logger.</param>
public sealed class TrafficHubNotifier(
    ITrafficStore trafficStore,
    IHubContext<TrafficHub> hubContext,
    ILogger<TrafficHubNotifier> logger) : IHostedService
{
    private bool _isSubscribed;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_isSubscribed)
            return Task.CompletedTask;

        trafficStore.OnRecordAdded += OnRecordAdded;
        trafficStore.OnRecordUpdated += OnRecordUpdated;
        _isSubscribed = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (!_isSubscribed)
            return Task.CompletedTask;

        trafficStore.OnRecordAdded -= OnRecordAdded;
        trafficStore.OnRecordUpdated -= OnRecordUpdated;
        _isSubscribed = false;
        return Task.CompletedTask;
    }

    private void OnRecordAdded(HttpTrafficRecord record)
    {
        _ = BroadcastRecordAsync("RecordAdded", record);
    }

    private void OnRecordUpdated(HttpTrafficRecord record)
    {
        _ = BroadcastRecordAsync("RecordUpdated", record);
    }

    private async Task BroadcastRecordAsync(string method, HttpTrafficRecord record)
    {
        try
        {
            await hubContext.Clients.All
                .SendAsync(method, record)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to push HttpLens record to SignalR clients.");
        }
    }
}
