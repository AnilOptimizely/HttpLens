using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Lens.Abstractions;

namespace Lens.Core.Exporters;

/// <summary>Posts entries to Seq as CLEF (<c>/api/events/raw?clef</c>).</summary>
public sealed class SeqLensExporter : ILensExporter, IDisposable
{
    private static readonly HttpRequestOptionsKey<bool> SkipCaptureKey = new("HttpLens.CapturedByHandler");
    private readonly HttpClient _client;
    private readonly Uri _endpoint;
    private readonly string? _apiKey;

    /// <summary>Creates the exporter.</summary>
    /// <param name="serverUrl">Seq base URL, e.g. <c>http://localhost:5341</c>.</param>
    /// <param name="apiKey">Optional Seq API key.</param>
    /// <param name="handler">Optional message handler (for tests or proxies).</param>
    public SeqLensExporter(string serverUrl, string? apiKey = null, HttpMessageHandler? handler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverUrl);
        _endpoint = new Uri(new Uri(serverUrl.TrimEnd('/') + "/"), "api/events/raw?clef");
        _apiKey = apiKey;
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
    }

    /// <inheritdoc />
    public string Name => "seq";

    /// <inheritdoc />
    public async Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken)
    {
        var body = new StringBuilder();
        foreach (var entry in entries)
            body.AppendLine(ToClef(entry));

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(body.ToString(), Encoding.UTF8)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.serilog.clef");
        if (!string.IsNullOrEmpty(_apiKey))
            request.Headers.Add("X-Seq-ApiKey", _apiKey);

        // Prevent HttpLens from capturing its own export traffic.
        request.Options.Set(SkipCaptureKey, true);

        using var response = await _client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    internal static string ToClef(LensEntry entry)
    {
        var properties = new Dictionary<string, object?>
        {
            ["@t"] = entry.Timestamp.UtcDateTime.ToString("O"),
            ["@mt"] = "{LensModule}/{LensKind}: {Summary}",
            ["@l"] = entry.Severity switch { LensSeverity.Error => "Error", LensSeverity.Warning => "Warning", _ => "Information" },
            ["LensModule"] = entry.Module,
            ["LensKind"] = entry.Kind,
            ["Summary"] = entry.Summary,
            ["LensEntryId"] = entry.Id,
            ["DurationMs"] = entry.Duration?.TotalMilliseconds,
            ["CorrelationId"] = entry.CorrelationId
        };
        if (entry.CorrelationId is { Length: 32 })
            properties["@tr"] = entry.CorrelationId;
        foreach (var (key, value) in entry.Data)
            properties.TryAdd(key, value);

        return JsonSerializer.Serialize(properties);
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();
}
