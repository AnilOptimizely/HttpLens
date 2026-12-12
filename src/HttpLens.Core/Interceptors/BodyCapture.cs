using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace HttpLens.Core.Interceptors;

/// <summary>Result of a body capture.</summary>
/// <param name="Body">The captured (possibly truncated and redacted) body text, or <see langword="null"/> when not captured.</param>
/// <param name="SizeBytes">The body size in bytes when known.</param>
/// <param name="IsPending">
/// <see langword="true"/> when the body is captured as the application reads it; the final result is delivered
/// to the completion callback passed to <see cref="BodyCapture.CaptureRequestAsync"/> or
/// <see cref="BodyCapture.CaptureResponseAsync"/>.
/// </param>
public readonly record struct BodyCaptureResult(string? Body, long? SizeBytes, bool IsPending = false);

/// <summary>
/// Helpers for capturing HTTP content bodies without consuming the stream and without buffering or reading
/// ahead of the application.
/// </summary>
/// <remarks>
/// In-memory content (<see cref="ByteArrayContent"/>, <see cref="StringContent"/>, <see cref="FormUrlEncodedContent"/>,
/// <see cref="ReadOnlyMemoryContent"/>) is captured immediately. Any other content is wrapped so that the first
/// <c>maxSize</c> bytes are copied while the transport (requests) or the application (responses) reads it; the
/// HTTP call is never delayed by HttpLens. Binary and streaming media types are not captured.
/// </remarks>
public static class BodyCapture
{
    private static readonly string[] StreamingMediaTypes =
    [
        "text/event-stream",
        "application/x-ndjson",
        "application/ndjson",
        "application/jsonl",
        "application/json-seq",
        "application/stream+json",
        "multipart/x-mixed-replace",
    ];

    private static readonly string[] TextualApplicationMediaTypes =
    [
        "application/json",
        "application/xml",
        "application/x-www-form-urlencoded",
        "application/javascript",
        "application/ecmascript",
        "application/graphql",
        "application/x-yaml",
        "application/yaml",
    ];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Reads up to <paramref name="maxSize"/> bytes from <paramref name="content"/>. Content that is not already
    /// in memory is buffered first so it remains readable afterwards; prefer <see cref="CaptureRequestAsync"/> and
    /// <see cref="CaptureResponseAsync"/>, which never buffer.
    /// </summary>
    public static async Task<(string? Body, long? SizeBytes)> CaptureAsync(
        HttpContent? content,
        int maxSize,
        CancellationToken cancellationToken)
    {
        if (content is null)
            return (null, null);

        var length = content.Headers.ContentLength;
        if (maxSize <= 0 || !IsCapturable(content.Headers.ContentType))
            return (null, length);

        if (!IsInMemory(content) && length > maxSize)
            return (null, length);

        try
        {
            await content.LoadIntoBufferAsync();
            var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
            var result = Build(bytes, BodyEnd.EndOfStream, bytes.Length, length, content.Headers.ContentType, maxSize, null);
            return (result.Body, result.SizeBytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return (null, length);
        }
    }

    /// <summary>
    /// Captures an outbound request body. In-memory content is captured immediately. Other content is replaced
    /// on <paramref name="request"/> by a wrapper that copies up to <paramref name="maxSize"/> bytes while the
    /// transport sends it; the result is delivered to <paramref name="onCompleted"/>. The wrapper re-serializes
    /// the original content, so retry handlers can resend it whenever the original content supports that.
    /// </summary>
    /// <param name="request">The outbound request.</param>
    /// <param name="maxSize">Maximum number of bytes to keep.</param>
    /// <param name="redact">Optional transform applied to the captured text before the truncation marker is added.</param>
    /// <param name="onCompleted">Receives the result of a deferred capture. When <see langword="null"/>, non in-memory content is not captured.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task<BodyCaptureResult> CaptureRequestAsync(
        HttpRequestMessage request,
        int maxSize,
        Func<string, string>? redact,
        Action<BodyCaptureResult>? onCompleted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A retry that re-enters the handler must not wrap the wrapper again.
        if (request.Content is CapturingContent previous)
            request.Content = previous.Inner;

        return CaptureCoreAsync(request.Content, maxSize, redact, onCompleted, replacement => request.Content = replacement, cancellationToken);
    }

    /// <summary>
    /// Captures an inbound response body. In-memory content is captured immediately. Other content is replaced
    /// on <paramref name="response"/> by a wrapper that copies up to <paramref name="maxSize"/> bytes while the
    /// application reads it; the result is delivered to <paramref name="onCompleted"/> when the application
    /// reaches the end of the body, reads past the limit, or disposes the response.
    /// </summary>
    /// <param name="response">The inbound response.</param>
    /// <param name="maxSize">Maximum number of bytes to keep.</param>
    /// <param name="redact">Optional transform applied to the captured text before the truncation marker is added.</param>
    /// <param name="onCompleted">Receives the result of a deferred capture. When <see langword="null"/>, non in-memory content is not captured.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task<BodyCaptureResult> CaptureResponseAsync(
        HttpResponseMessage response,
        int maxSize,
        Func<string, string>? redact,
        Action<BodyCaptureResult>? onCompleted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        return CaptureCoreAsync(response.Content, maxSize, redact, onCompleted, replacement => response.Content = replacement, cancellationToken);
    }

    private static async Task<BodyCaptureResult> CaptureCoreAsync(
        HttpContent? content,
        int maxSize,
        Func<string, string>? redact,
        Action<BodyCaptureResult>? onCompleted,
        Action<HttpContent> replace,
        CancellationToken cancellationToken)
    {
        if (content is null)
            return default;

        var contentType = content.Headers.ContentType;
        var length = content.Headers.ContentLength;
        if (maxSize <= 0 || !IsCapturable(contentType))
            return new BodyCaptureResult(null, length);

        if (IsInMemory(content))
        {
            try
            {
                var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
                return Build(bytes, BodyEnd.EndOfStream, bytes.Length, length, contentType, maxSize, redact);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return new BodyCaptureResult(null, length);
            }
        }

        if (onCompleted is null)
            return new BodyCaptureResult(null, length);

        replace(new CapturingContent(content, maxSize, (tap, end) =>
            onCompleted(Build(tap.Captured, end, tap.Total, length, contentType, maxSize, redact))));
        return new BodyCaptureResult(null, length, IsPending: true);
    }

    private static BodyCaptureResult Build(
        ReadOnlySpan<byte> data,
        BodyEnd end,
        long seen,
        long? declaredLength,
        MediaTypeHeaderValue? contentType,
        int maxSize,
        Func<string, string>? redact)
    {
        var truncated = end == BodyEnd.Truncated || data.Length > maxSize;
        var kept = data[..Math.Min(data.Length, maxSize)];
        var complete = end == BodyEnd.EndOfStream && !truncated;
        long? size = end == BodyEnd.EndOfStream ? seen : declaredLength;

        try
        {
            if (string.IsNullOrEmpty(contentType?.MediaType) && !LooksLikeText(kept, complete))
                return new BodyCaptureResult(null, size);

            // When the body was cut, drop a trailing partial multi-byte character instead of emitting U+FFFD.
            var text = Decode(kept, GetEncoding(contentType), flush: complete);
            if (redact is not null)
                text = redact(text);

            if (truncated)
            {
                long? total = end == BodyEnd.EndOfStream ? seen : declaredLength;
                text += total is { } t
                    ? $"\n--- TRUNCATED ({t} bytes total) ---"
                    : $"\n--- TRUNCATED (more than {maxSize} bytes) ---";
            }
            else if (end == BodyEnd.Abandoned)
            {
                text += $"\n--- INCOMPLETE (the application stopped after {seen} bytes) ---";
            }

            return new BodyCaptureResult(text, size);
        }
        catch
        {
            return new BodyCaptureResult(null, size);
        }
    }

    private static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding, bool flush)
    {
        if (bytes.IsEmpty)
            return string.Empty;

        var decoder = encoding.GetDecoder();
        var chars = new char[decoder.GetCharCount(bytes, flush)];
        var written = decoder.GetChars(bytes, chars, flush);
        return new string(chars, 0, written);
    }

    /// <summary>
    /// Heuristic for content without a Content-Type: valid UTF-8 with no control characters other than
    /// tab, line feed, form feed and carriage return.
    /// </summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> bytes, bool complete)
    {
        foreach (var b in bytes)
        {
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\f' or (byte)'\r'))
                return false;
        }

        try
        {
            StrictUtf8.GetDecoder().GetCharCount(bytes, flush: complete);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the media type is textual and not a streaming format.
    /// Content without a Content-Type is treated as capturable and checked for binary data when captured.
    /// </summary>
    public static bool IsCapturable(MediaTypeHeaderValue? contentType)
    {
        var mediaType = contentType?.MediaType;
        if (string.IsNullOrEmpty(mediaType))
            return true;

        foreach (var streaming in StreamingMediaTypes)
        {
            if (mediaType.Equals(streaming, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            return true;

        if (mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase) ||
            mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var textual in TextualApplicationMediaTypes)
        {
            if (mediaType.Equals(textual, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsInMemory(HttpContent content) =>
        content is ByteArrayContent or ReadOnlyMemoryContent;

    private static Encoding GetEncoding(MediaTypeHeaderValue? contentType)
    {
        var charset = contentType?.CharSet?.Trim('"');
        if (!string.IsNullOrEmpty(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset);
            }
            catch (ArgumentException)
            {
                // Unknown charset — fall back to UTF-8.
            }
        }

        return Encoding.UTF8;
    }

    private enum BodyEnd
    {
        EndOfStream,
        Truncated,
        Abandoned,
    }

    /// <summary>Copies the first <c>maxSize</c> bytes that flow through it and reports completion once.</summary>
    private sealed class BodyTap(int maxSize, Action<BodyTap, BodyEnd> onComplete)
    {
        private byte[] _buffer = [];
        private int _count;
        private int _done;

        public long Total { get; private set; }

        public ReadOnlySpan<byte> Captured => _buffer.AsSpan(0, _count);

        public void Append(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty || Volatile.Read(ref _done) != 0)
                return;

            var take = Math.Min(maxSize - _count, data.Length);
            if (take > 0)
            {
                EnsureCapacity(_count + take);
                data[..take].CopyTo(_buffer.AsSpan(_count));
                _count += take;
            }

            Total += data.Length;
            if (Total > maxSize)
                Complete(BodyEnd.Truncated);
        }

        public void Complete(BodyEnd end)
        {
            if (Interlocked.Exchange(ref _done, 1) != 0)
                return;

            try
            {
                onComplete(this, end);
            }
            catch
            {
                // Capture is best-effort and must never break the HTTP call.
            }
        }

        private void EnsureCapacity(int needed)
        {
            if (_buffer.Length >= needed)
                return;

            var grown = (int)Math.Min(maxSize, Math.Max(4096L, _buffer.Length * 2L));
            Array.Resize(ref _buffer, Math.Max(needed, grown));
        }
    }

    /// <summary>
    /// Wraps content so its bytes are tapped as they are serialized (requests) or read (responses).
    /// </summary>
    private sealed class CapturingContent : HttpContent
    {
        private readonly int _maxSize;
        private readonly Action<BodyTap, BodyEnd> _onComplete;

        public CapturingContent(HttpContent inner, int maxSize, Action<BodyTap, BodyEnd> onComplete)
        {
            Inner = inner;
            _maxSize = maxSize;
            _onComplete = onComplete;

            foreach (var header in inner.Headers)
                Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        public HttpContent Inner { get; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var tap = new BodyTap(_maxSize, _onComplete);
            try
            {
                await Inner.CopyToAsync(new TapWriteStream(stream, tap), context, cancellationToken);
                tap.Complete(BodyEnd.EndOfStream);
            }
            finally
            {
                tap.Complete(BodyEnd.Abandoned);
            }
        }

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            CreateContentReadStreamAsync(CancellationToken.None);

        protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            new TapReadStream(await Inner.ReadAsStreamAsync(cancellationToken), new BodyTap(_maxSize, _onComplete));

        protected override bool TryComputeLength(out long length)
        {
            var innerLength = Inner.Headers.ContentLength;
            length = innerLength ?? 0;
            return innerLength.HasValue;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Read-only stream that taps bytes as the application reads them.</summary>
    private sealed class TapReadStream(Stream inner, BodyTap tap) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int n;
            try
            {
                n = inner.Read(buffer);
            }
            catch
            {
                tap.Complete(BodyEnd.Abandoned);
                throw;
            }

            Observe(buffer[..n]);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int n;
            try
            {
                n = await inner.ReadAsync(buffer, cancellationToken);
            }
            catch
            {
                tap.Complete(BodyEnd.Abandoned);
                throw;
            }

            Observe(buffer.Span[..n]);
            return n;
        }

        private void Observe(ReadOnlySpan<byte> read)
        {
            if (read.IsEmpty)
                tap.Complete(BodyEnd.EndOfStream);
            else
                tap.Append(read);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tap.Complete(BodyEnd.Abandoned);
                inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            tap.Complete(BodyEnd.Abandoned);
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }

    /// <summary>Write-only stream that taps bytes on their way to the transport stream (which it does not own).</summary>
    private sealed class TapWriteStream(Stream destination, BodyTap tap) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            tap.Append(buffer);
            destination.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            tap.Append(buffer.Span);
            return destination.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush() => destination.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => destination.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
