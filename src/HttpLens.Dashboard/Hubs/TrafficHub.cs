using Microsoft.AspNetCore.SignalR;

namespace HttpLens.Dashboard.Hubs;

/// <summary>
/// SignalR hub for real-time traffic updates. Clients receive <c>RecordAdded</c> and <c>RecordUpdated</c>
/// messages. The enabled switch, IP allowlist and API key are enforced by the endpoint security gate on both
/// negotiate and connect requests, before the hub is reached.
/// </summary>
public sealed class TrafficHub : Hub
{
}
