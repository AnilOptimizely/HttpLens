using System.Net.Http.Headers;
using System.Text;

namespace HttpLens.Core.Interceptors;

/// <summary>Result of a body capture.</summary>
/// <param name="Body">The captured (possibly truncated and redacted) body text, or <see langword="null"/> when not captured.</param>
/// <param name="SizeBytes">The body size in bytes when known.</param>
public readonly record struct BodyCaptureResult(string? Body, long? SizeBytes);

/// <summary>
/// Helpers for reading HTTP content bodies without consuming the stream and without buffering
/// unbounded or streaming payloads.
/// </summary>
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

    /// <summary>
    /// Reads up to <paramref name="maxSize"/> characters from <paramref name="content"/> using request-body
    /// semantics (see <see cref="CaptureRequestAsync"/>). The content remains readable afterwards.
    /// </summary>
    public static async Task<(string? Body, long? SizeBytes)> CaptureAsync(
        HttpContent? content,
        int maxSize,
        CancellationToken cancellationToken)
    {
        var result = await CaptureBufferedAsync(content, maxSize, null, cancellationToken);
        return (result.Body, result.SizeBytes);
    }

    /// <summary>
    /// Captures an outbound request body. Binary and streaming media types are skipped, as is content whose
    /// <c>Content-Length</c> exceeds <paramref name="maxSize"/>. Otherwise the content is buffered (so it stays
    /// re-sendable by retry handlers) and truncated to <paramref name="maxSize"/> characters.
    /// </summary>
    /// <param name="content">The request content.</param>
    /// <param name="maxSize">Maximum number of characters to keep.</param>
    /// <param name="redact">Optional transform applied to the captured text before the truncation marker is added.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task<BodyCaptureResult> CaptureRequestAsync(
        HttpContent? content,
        int maxSize,
        Func<string, string>? redact,
        CancellationToken cancellationToken) =>
        CaptureBufferedAsync(content, maxSize, redact, cancellationToken);

    /// <summary>
    /// Captures a response body without buffering more than <paramref name="maxSize"/> bytes. Binary and
    /// streaming media types (for example <c>text/event-stream</c>) are skipped entirely. When
    /// <c>Content-Length</c> is known and within the limit the content is buffered; otherwise only the first
    /// <paramref name="maxSize"/> bytes are read and <see cref="HttpResponseMessage.Content"/> is replaced with
    /// content that replays those bytes followed by the rest of the original stream.
    /// </summary>
    /// <param name="response">The inbound response.</param>
    /// <param name="maxSize">Maximum number of bytes to keep.</param>
    /// <param name="redact">Optional transform applied to the captured text before the truncation marker is added.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<BodyCaptureResult> CaptureResponseAsync(
        HttpResponseMessage response,
        int maxSize,
        Func<string, string>? redact,
        CancellationToken cancellationToken)
    {
        var content = response.Content;
        if (content is null)
            return default;

        var length = content.Headers.ContentLength;
        if (!IsCapturable(content.Headers.ContentType) || maxSize <= 0)
            return new BodyCaptureResult(null, length);

        if (IsInMemory(content) || length <= maxSize)
            return await CaptureBufferedAsync(content, maxSize, redact, cancellationToken);

        try
        {
            var stream = await content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[maxSize + 1];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
                if (n == 0)
                    break;
                read += n;
            }

            var reachedEnd = read < buffer.Length;
            var kept = Math.Min(read, maxSize);
            var text = GetEncoding(content.Headers.ContentType).GetString(buffer, 0, kept);
            if (redact is not null)
                text = redact(text);

            HttpContent replacement;
            if (reachedEnd)
            {
                await stream.DisposeAsync();
                replacement = new ByteArrayContent(buffer, 0, read);
            }
            else
            {
                replacement = new StreamContent(new PrefixedStream(buffer.AsMemory(0, read), stream));
            }

            CopyHeaders(content.Headers, replacement.Headers);
            response.Content = replacement;

            if (reachedEnd)
                return new BodyCaptureResult(text, read);

            var marker = length is { } total
                ? $"\n--- TRUNCATED ({total} bytes total) ---"
                : $"\n--- TRUNCATED (more than {maxSize} bytes) ---";
            return new BodyCaptureResult(text + marker, length);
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

    private static async Task<BodyCaptureResult> CaptureBufferedAsync(
        HttpContent? content,
        int maxSize,
        Func<string, string>? redact,
        CancellationToken cancellationToken)
    {
        if (content is null)
            return default;

        var length = content.Headers.ContentLength;
        if (!IsCapturable(content.Headers.ContentType))
            return new BodyCaptureResult(null, length);

        if (!IsInMemory(content) && length > maxSize)
            return new BodyCaptureResult(null, length);

        try
        {
            await content.LoadIntoBufferAsync();

            var text = await content.ReadAsStringAsync(cancellationToken);
            var sizeBytes = Encoding.UTF8.GetByteCount(text);
            var totalChars = text.Length;

            if (totalChars > maxSize)
                text = text[..maxSize];

            if (redact is not null)
                text = redact(text);

            if (totalChars > maxSize)
                text += $"\n--- TRUNCATED ({totalChars} chars total) ---";

            return new BodyCaptureResult(text, sizeBytes);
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

    /// <summary>
    /// Returns <see langword="true"/> when the media type is textual and not a streaming format.
    /// Content without a Content-Type is treated as capturable.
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

    private static void CopyHeaders(HttpContentHeaders source, HttpContentHeaders destination)
    {
        foreach (var header in source)
        {
            destination.Remove(header.Key);
            destination.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    /// <summary>Read-only stream that replays a captured prefix and then continues with the inner stream.</summary>
    private sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
    {
        private ReadOnlyMemory<byte> _prefix = prefix;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_prefix.IsEmpty)
                return inner.Read(buffer);

            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix.Span[..n].CopyTo(buffer);
            _prefix = _prefix[n..];
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_prefix.IsEmpty)
                return inner.ReadAsync(buffer, cancellationToken);

            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix.Span[..n].CopyTo(buffer.Span);
            _prefix = _prefix[n..];
            return ValueTask.FromResult(n);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }
}
