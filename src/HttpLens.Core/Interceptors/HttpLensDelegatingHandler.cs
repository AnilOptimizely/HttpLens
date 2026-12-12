using System.Diagnostics;
using HttpLens.Core.Configuration;
using HttpLens.Core.Models;
using HttpLens.Core.Redaction;
using HttpLens.Core.Storage;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.Interceptors;

/// <summary>
/// A <see cref="DelegatingHandler"/> that captures every outbound HTTP request/response
/// and stores it in the <see cref="ITrafficStore"/>.
/// </summary>
/// <param name="store">The singleton traffic store.</param>
/// <param name="optionsMonitor">HttpLens configuration monitor supporting runtime reloading.</param>
public sealed class HttpLensDelegatingHandler(ITrafficStore store, IOptionsMonitor<HttpLensOptions> optionsMonitor) : DelegatingHandler
{
    private readonly ITrafficStore _store = store;
    private readonly IOptionsMonitor<HttpLensOptions> _optionsMonitor = optionsMonitor;

    /// <summary>
    /// The <c>IHttpClientFactory</c> client name recorded on captured traffic. Set automatically when the
    /// handler is attached by <c>AddHttpLens</c>; defaults to <c>(unnamed)</c>.
    /// </summary>
    public string ClientName { get; set; } = "(unnamed)";

    internal InboundRequestPathResolver? InboundRequestPathResolver { get; set; }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var options = _optionsMonitor.CurrentValue;

        // Master switch — pass through without capturing when disabled.
        if (!options.IsEnabled)
            return await base.SendAsync(request, cancellationToken);

        // URL pattern filtering — skip capture if the URL is excluded or not included.
        var requestUri = request.RequestUri?.ToString() ?? string.Empty;
        if (!UrlPatternMatcher.ShouldCapture(requestUri, options.ExcludeUrlPatterns, options.IncludeUrlPatterns))
            return await base.SendAsync(request, cancellationToken);

        var bodyRedactor = TrafficRedactor.ForBody(options);
        var recordSync = new object();
        var recordAdded = false;

        var record = new HttpTrafficRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            HttpClientName = ClientName,
            RequestMethod = request.Method.Method,
            RequestUri = TrafficRedactor.RedactUri(requestUri, TrafficRedactor.ForQuery(options)),
            InboundRequestPath = InboundRequestPathResolver is { } resolver
                ? resolver.Resolve()
                : Interceptors.InboundRequestPathResolver.FromActivity(Activity.Current),
            TraceId = Activity.Current?.TraceId.ToString(),
            ParentSpanId = Activity.Current?.SpanId.ToString(),
            // Capture request
            RequestHeaders = HeaderSnapshot.Capture(request.Headers, request.Content?.Headers),
            RequestContentType = request.Content?.Headers.ContentType?.ToString()
        };

        void CompleteDeferred(Action<HttpTrafficRecord> apply)
        {
            bool update;
            lock (recordSync)
            {
                apply(record);
                update = recordAdded;
            }

            if (update)
            {
                try
                {
                    _store.Update(record);
                }
                catch
                {
                    // Best-effort: a failing store must not break the application's read of the body.
                }
            }
        }

        if (options.CaptureRequestBody)
        {
            var contentType = record.RequestContentType;
            var captured = await BodyCapture.CaptureRequestAsync(
                request,
                options.MaxBodyCaptureSize,
                text => TrafficRedactor.RedactBody(text, contentType, bodyRedactor),
                result => CompleteDeferred(r =>
                {
                    r.RequestBody = result.Body;
                    r.RequestBodySizeBytes = result.SizeBytes;
                }),
                cancellationToken);
            record.RequestBody = captured.Body;
            record.RequestBodySizeBytes = captured.SizeBytes;
        }

        var stopwatch = Stopwatch.StartNew();

        // Signal to DiagnosticInterceptor that this request is being captured by the handler.
        // Set BEFORE base.SendAsync so the flag is visible when the DiagnosticListener
        // events fire from within the inner handler pipeline.
        request.Options.Set(new HttpRequestOptionsKey<bool>("HttpLens.CapturedByHandler"), true);

        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            stopwatch.Stop();

            // Capture response
            record.ResponseStatusCode = (int)response.StatusCode;
            record.ResponseHeaders = HeaderSnapshot.Capture(response.Headers, response.Content?.Headers);
            record.ResponseContentType = response.Content?.Headers.ContentType?.ToString();
            record.IsSuccess = response.IsSuccessStatusCode;

            if (options.CaptureResponseBody)
            {
                var contentType = record.ResponseContentType;
                var captured = await BodyCapture.CaptureResponseAsync(
                    response,
                    options.MaxBodyCaptureSize,
                    text => TrafficRedactor.RedactBody(text, contentType, bodyRedactor),
                    result => CompleteDeferred(r =>
                    {
                        r.ResponseBody = result.Body;
                        r.ResponseBodySizeBytes = result.SizeBytes;
                    }),
                    cancellationToken);
                record.ResponseBody = captured.Body;
                record.ResponseBodySizeBytes = captured.SizeBytes;
            }

            return response;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            record.IsSuccess = false;
            record.Exception = ex.ToString();
            throw;
        }
        finally
        {
            record.Duration = stopwatch.Elapsed;

            // Read retry context from request options (set by RetryDetectionHandler).
            if (request.Options.TryGetValue(new HttpRequestOptionsKey<Guid>("HttpLens.RetryGroupId"), out var groupId))
                record.RetryGroupId = groupId;
            if (request.Options.TryGetValue(new HttpRequestOptionsKey<int>("HttpLens.AttemptNumber"), out var attempt))
                record.AttemptNumber = attempt;

            // Mask sensitive headers before storing.
            record.RequestHeaders = SensitiveHeaderMasker.Mask(record.RequestHeaders, options.SensitiveHeaders);
            record.ResponseHeaders = SensitiveHeaderMasker.Mask(record.ResponseHeaders, options.SensitiveHeaders);

            lock (recordSync)
            {
                _store.Add(record);
                recordAdded = true;
            }
        }
    }
}
