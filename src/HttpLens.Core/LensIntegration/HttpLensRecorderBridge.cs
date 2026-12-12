using System.Globalization;
using HttpLens.Core.Configuration;
using HttpLens.Core.Models;
using HttpLens.Core.Storage;
using Lens.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.LensIntegration;

/// <summary>
/// Mirrors every captured <see cref="HttpTrafficRecord"/> into the shared <see cref="ILensRecorder"/>
/// as a <see cref="LensEntry"/> whose payload is a copy redacted by the shared <see cref="IRedactionPipeline"/>.
/// </summary>
internal sealed class HttpLensRecorderBridge(
    ITrafficStore store,
    ILensRecorder recorder,
    IRedactionPipeline redaction,
    IOptionsMonitor<HttpLensOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (recorder.IsActive)
            store.OnRecordAdded += OnRecordAdded;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        store.OnRecordAdded -= OnRecordAdded;
        return Task.CompletedTask;
    }

    private void OnRecordAdded(HttpTrafficRecord record)
    {
        // Runs inside the HttpClient pipeline: diagnostics must never fail the app's request.
        try
        {
            recorder.Record(ToEntry(record));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Lens: failed to mirror HTTP record {record.Id}: {ex.Message}");
        }
    }

    internal LensEntry ToEntry(HttpTrafficRecord record)
    {
        var payload = Redact(record);
        var status = record.ResponseStatusCode?.ToString(CultureInfo.InvariantCulture) ?? "ERR";

        return new LensEntry(HttpLensModule.ModuleId, "request", $"{payload.RequestMethod} {payload.RequestUri} → {status}")
        {
            Id = record.Id,
            Timestamp = record.Timestamp,
            Duration = record.Duration,
            CorrelationId = record.TraceId,
            Severity = record.Exception is not null || record.ResponseStatusCode >= 500
                ? LensSeverity.Error
                : record.ResponseStatusCode >= 400 ? LensSeverity.Warning : LensSeverity.Info,
            Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["method"] = payload.RequestMethod,
                ["url"] = payload.RequestUri,
                ["status"] = record.ResponseStatusCode?.ToString(CultureInfo.InvariantCulture),
                ["client"] = record.HttpClientName,
                ["attempt"] = record.AttemptNumber.ToString(CultureInfo.InvariantCulture)
            },
            Payload = payload
        };
    }

    private HttpTrafficRecord Redact(HttpTrafficRecord record)
    {
        var sensitiveHeaders = options.CurrentValue.SensitiveHeaders;
        return new HttpTrafficRecord
        {
            Id = record.Id,
            Timestamp = record.Timestamp,
            Duration = record.Duration,
            HttpClientName = record.HttpClientName,
            RequestMethod = record.RequestMethod,
            RequestUri = redaction.RedactUrl(record.RequestUri),
            RequestHeaders = RedactHeaders(record.RequestHeaders, sensitiveHeaders),
            RequestBody = redaction.RedactBody(record.RequestBody),
            RequestContentType = record.RequestContentType,
            RequestBodySizeBytes = record.RequestBodySizeBytes,
            ResponseStatusCode = record.ResponseStatusCode,
            ResponseHeaders = RedactHeaders(record.ResponseHeaders, sensitiveHeaders),
            ResponseBody = redaction.RedactBody(record.ResponseBody),
            ResponseContentType = record.ResponseContentType,
            ResponseBodySizeBytes = record.ResponseBodySizeBytes,
            IsSuccess = record.IsSuccess,
            Exception = record.Exception,
            TraceId = record.TraceId,
            ParentSpanId = record.ParentSpanId,
            InboundRequestPath = record.InboundRequestPath,
            AttemptNumber = record.AttemptNumber,
            RetryGroupId = record.RetryGroupId
        };
    }

    private Dictionary<string, string[]> RedactHeaders(Dictionary<string, string[]> headers, HashSet<string> sensitiveHeaders)
    {
        var result = new Dictionary<string, string[]>(headers.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in headers)
        {
            result[name] = redaction.IsSensitive(name) || sensitiveHeaders.Contains(name)
                ? [.. values.Select(_ => redaction.Placeholder)]
                : values;
        }

        return result;
    }
}
