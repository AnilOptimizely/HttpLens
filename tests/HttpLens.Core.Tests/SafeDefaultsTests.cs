using System.Net;
using System.Text;
using HttpLens.Core.Configuration;
using HttpLens.Core.Extensions;
using HttpLens.Core.Interceptors;
using HttpLens.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace HttpLens.Core.Tests;

/// <summary>Tests for the HttpLens 2.0 safe-by-default behaviour (environment gating, redaction, streaming).</summary>
public class SafeDefaultsTests
{
    private const string FakeValue = "placeholder-not-a-credential";
    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class StaticOptionsMonitor(HttpLensOptions value) : IOptionsMonitor<HttpLensOptions>
    {
        public HttpLensOptions CurrentValue => value;
        public HttpLensOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<HttpLensOptions, string?> listener) => null;
    }

    /// <summary>A stream that returns <paramref name="first"/> and then blocks until <paramref name="release"/> completes.</summary>
    private sealed class BlockingStream(byte[] first, Task release) : Stream
    {
        private bool _sentFirst;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirst)
            {
                _sentFirst = true;
                first.CopyTo(buffer);
                return first.Length;
            }

            await release.WaitAsync(cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private static ServiceProvider BuildFactoryProvider(
        IHostEnvironment? environment,
        Action<HttpLensOptions>? configure,
        Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var services = new ServiceCollection();
        if (environment is not null)
            services.AddSingleton(environment);
        services.AddHttpLens(configure);
        services.AddHttpClient("github").ConfigurePrimaryHttpMessageHandler(() => new StubHandler(respond));
        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage Ok(string body = "{}", string mediaType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private static (HttpClient Client, ITrafficStore Store) BuildHandlerClient(HttpMessageHandler inner, Action<HttpLensOptions>? configure = null)
    {
        var options = new HttpLensOptions();
        configure?.Invoke(options);
        var store = new InMemoryTrafficStore(Options.Create(options));
        var handler = new HttpLensDelegatingHandler(store, new StaticOptionsMonitor(options)) { InnerHandler = inner };
        return (new HttpClient(handler), store);
    }

    // ── A1: environment gating ────────────────────────────────────────────────

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task FactoryClient_OutsideDevelopmentWithNoConfig_IsNotCaptured(string environmentName)
    {
        using var provider = BuildFactoryProvider(new TestEnvironment(environmentName), null, _ => Ok());
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("github");

        await client.GetAsync("https://api.example.com/repos");

        Assert.Empty(provider.GetRequiredService<ITrafficStore>().GetAll());
    }

    [Fact]
    public async Task FactoryClient_WithoutHostEnvironment_IsNotCaptured()
    {
        using var provider = BuildFactoryProvider(null, null, _ => Ok());
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("github");

        await client.GetAsync("https://api.example.com/repos");

        Assert.Empty(provider.GetRequiredService<ITrafficStore>().GetAll());
    }

    [Fact]
    public async Task FactoryClient_InDevelopment_IsCapturedWithClientName()
    {
        using var provider = BuildFactoryProvider(new TestEnvironment("Development"), null, _ => Ok());
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("github");

        await client.GetAsync("https://api.example.com/repos");

        var record = Assert.Single(provider.GetRequiredService<ITrafficStore>().GetAll());
        Assert.Equal("github", record.HttpClientName);
    }

    [Fact]
    public async Task FactoryClient_AllowAllEnvironments_IsCapturedInProduction()
    {
        using var provider = BuildFactoryProvider(new TestEnvironment("Production"), o => o.AllowAllEnvironments = true, _ => Ok());
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("github");

        await client.GetAsync("https://api.example.com/repos");

        Assert.Single(provider.GetRequiredService<ITrafficStore>().GetAll());
    }

    [Fact]
    public async Task FactoryClient_ExplicitAllowedEnvironment_IsCaptured()
    {
        using var provider = BuildFactoryProvider(
            new TestEnvironment("Staging"),
            o => o.AllowedEnvironments = ["Staging"],
            _ => Ok());
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("github");

        await client.GetAsync("https://api.example.com/repos");

        Assert.Single(provider.GetRequiredService<ITrafficStore>().GetAll());
    }

    [Fact]
    public void EnvironmentOverload_InProductionWithNoConfig_RegistersNothing()
    {
        var services = new ServiceCollection();
        services.AddHttpLens(new TestEnvironment("Production"));

        using var provider = services.BuildServiceProvider();

        Assert.Null(provider.GetService<ITrafficStore>());
    }

    [Fact]
    public void AddHttpLens_DoesNotRegisterHttpContextAccessor()
    {
        var services = new ServiceCollection();
        services.AddHttpLens();

        Assert.DoesNotContain(services, d => d.ServiceType.FullName == "Microsoft.AspNetCore.Http.IHttpContextAccessor");
    }

    // ── A3: body and query redaction ──────────────────────────────────────────

    [Fact]
    public async Task TokenEndpointResponse_IsStoredWithAccessTokenRedacted()
    {
        const string tokenResponse = """{"access_token":"eyJ.real.token","token_type":"Bearer","expires_in":3600}""";
        var (client, store) = BuildHandlerClient(new StubHandler(_ => Ok(tokenResponse)));

        var response = await client.PostAsync(
            "https://login.example.com/oauth/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = "app",
                ["client_secret"] = "s3cr3t",
            }));

        // The caller still receives the real token.
        Assert.Contains("eyJ.real.token", await response.Content.ReadAsStringAsync());

        var record = Assert.Single(store.GetAll());
        Assert.Contains("\"access_token\":\"[REDACTED]\"", record.ResponseBody);
        Assert.DoesNotContain("eyJ.real.token", record.ResponseBody);
        Assert.Contains("client_secret=[REDACTED]", record.RequestBody);
        Assert.Contains("client_id=app", record.RequestBody);
    }

    [Fact]
    public async Task SensitiveQueryParameters_AreRedactedInStoredUri()
    {
        Uri? sentUri = null;
        var (client, store) = BuildHandlerClient(new StubHandler(r => { sentUri = r.RequestUri; return Ok(); }));

        await client.GetAsync("https://api.example.com/cb?code=authcode&state=abc");

        Assert.Equal("https://api.example.com/cb?code=authcode&state=abc", sentUri!.ToString());
        var record = Assert.Single(store.GetAll());
        Assert.Equal("https://api.example.com/cb?code=[REDACTED]&state=abc", record.RequestUri);
    }

    // ── A6: streaming and size limits ─────────────────────────────────────────

    [Fact]
    public async Task ServerSentEvents_AreStreamedWithoutBuffering()
    {
        var release = new TaskCompletionSource();
        var firstChunk = Encoding.UTF8.GetBytes("data: hello\n\n");
        var (client, store) = BuildHandlerClient(new StubHandler(_ =>
        {
            var content = new StreamContent(new BlockingStream(firstChunk, release.Task));
            content.Headers.ContentType = new("text/event-stream");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync("https://api.example.com/events", HttpCompletionOption.ResponseHeadersRead, cts.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[64];
            var read = await stream.ReadAsync(buffer, cts.Token);

            Assert.Equal("data: hello\n\n", Encoding.UTF8.GetString(buffer, 0, read));
            var record = Assert.Single(store.GetAll());
            Assert.Null(record.ResponseBody);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task LargeUnknownLengthResponse_IsTruncatedButConsumerReceivesFullBody()
    {
        var payload = new string('x', 10_000);
        var (client, store) = BuildHandlerClient(
            new StubHandler(_ =>
            {
                var content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(payload)));
                content.Headers.ContentType = new("text/plain");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }),
            o => o.MaxBodyCaptureSize = 100);

        var body = await client.GetStringAsync("https://api.example.com/large");

        Assert.Equal(payload, body);
        var record = Assert.Single(store.GetAll());
        Assert.StartsWith(new string('x', 100), record.ResponseBody);
        Assert.Contains("TRUNCATED", record.ResponseBody);
    }

    [Fact]
    public async Task BinaryResponse_IsNotCaptured()
    {
        var (client, store) = BuildHandlerClient(new StubHandler(_ =>
        {
            var content = new ByteArrayContent([1, 2, 3, 4]);
            content.Headers.ContentType = new("application/octet-stream");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));

        var bytes = await client.GetByteArrayAsync("https://api.example.com/file");

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, bytes);
        var record = Assert.Single(store.GetAll());
        Assert.Null(record.ResponseBody);
        Assert.Equal(4, record.ResponseBodySizeBytes);
    }

    // ── Review follow-ups: streaming capture without blocking ─────────────────

    [Fact]
    public async Task ChunkedJsonLongPoll_ReturnsHeadersImmediately_AndBodyIsFilledInAsRead()
    {
        var release = new TaskCompletionSource();
        var firstChunk = Encoding.UTF8.GetBytes("""{"type":"ADDED"}""");
        var (client, store) = BuildHandlerClient(new StubHandler(_ =>
        {
            var content = new StreamContent(new BlockingStream(firstChunk, release.Task));
            content.Headers.ContentType = new("application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        var updated = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnRecordUpdated += r => updated.TrySetResult(r.ResponseBody);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync("https://k8s.example.com/api/v1/pods?watch=1", HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var record = Assert.Single(store.GetAll());
            Assert.Null(record.ResponseBody);

            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[64];
            var read = await stream.ReadAsync(buffer, cts.Token);
            Assert.Equal("""{"type":"ADDED"}""", Encoding.UTF8.GetString(buffer, 0, read));

            release.TrySetResult();
            Assert.Equal(0, await stream.ReadAsync(buffer, cts.Token));

            Assert.Equal("""{"type":"ADDED"}""", await updated.Task.WaitAsync(cts.Token));
            Assert.Equal(firstChunk.Length, record.ResponseBodySizeBytes);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task StreamingUpload_ReachesInnerHandlerBeforeBodyCompletes()
    {
        var release = new TaskCompletionSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstChunk = Encoding.UTF8.GetBytes($$"""{"password":"{{FakeValue}}","name":"a"}""");
        var inner = new DelegateHandler(async (request, ct) =>
        {
            entered.TrySetResult();
            await request.Content!.ReadAsByteArrayAsync(ct);
            return Ok();
        });
        var (client, store) = BuildHandlerClient(inner);

        var content = new StreamContent(new BlockingStream(firstChunk, release.Task));
        content.Headers.ContentType = new("application/json");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var send = client.PostAsync("https://api.example.com/upload", content, cts.Token);

        try
        {
            await entered.Task.WaitAsync(cts.Token);
        }
        finally
        {
            release.TrySetResult();
        }

        await send;
        var record = Assert.Single(store.GetAll());
        Assert.Equal("""{"password":"[REDACTED]","name":"a"}""", record.RequestBody);
        Assert.Equal(firstChunk.Length, record.RequestBodySizeBytes);
    }

    [Fact]
    public async Task LargeUnknownLengthRequest_IsNotBufferedBeyondLimit()
    {
        var payload = Encoding.UTF8.GetBytes(new string('x', 200_000));
        long received = 0;
        var inner = new DelegateHandler(async (request, ct) =>
        {
            received = (await request.Content!.ReadAsByteArrayAsync(ct)).Length;
            return Ok();
        });
        var (client, store) = BuildHandlerClient(inner, o => o.MaxBodyCaptureSize = 100);

        var content = new StreamContent(new MemoryStream(payload));
        content.Headers.ContentType = new("text/plain");
        await client.PostAsync("https://api.example.com/upload", content);

        Assert.Equal(payload.Length, received);
        var record = Assert.Single(store.GetAll());
        Assert.StartsWith(new string('x', 100) + "\n--- TRUNCATED", record.RequestBody);
    }

    [Fact]
    public async Task BinaryRequestWithoutContentType_IsNotStoredAsText()
    {
        var (client, store) = BuildHandlerClient(new StubHandler(_ => Ok()));

        await client.PostAsync("https://api.example.com/upload", new ByteArrayContent([0x00, 0x01, 0xFF, 0xFE]));

        var record = Assert.Single(store.GetAll());
        Assert.Null(record.RequestBody);
        Assert.Equal(4, record.RequestBodySizeBytes);
    }

    [Fact]
    public async Task TruncationInsideMultiByteCharacter_DropsThePartialCharacter()
    {
        var (client, store) = BuildHandlerClient(new StubHandler(_ => Ok("aaaa€", "text/plain")), o => o.MaxBodyCaptureSize = 5);

        await client.GetStringAsync("https://api.example.com/text");

        var record = Assert.Single(store.GetAll());
        Assert.StartsWith("aaaa\n--- TRUNCATED", record.ResponseBody);
        Assert.DoesNotContain('\uFFFD', record.ResponseBody);
    }

    [Fact]
    public async Task MaxIntCaptureLimit_CapturesBody()
    {
        var (client, store) = BuildHandlerClient(new StubHandler(_ => Ok("hello", "text/plain")), o => o.MaxBodyCaptureSize = int.MaxValue);

        await client.GetStringAsync("https://api.example.com/text");

        Assert.Equal("hello", Assert.Single(store.GetAll()).ResponseBody);
    }

    [Fact]
    public async Task UriUserInfo_IsNotStored()
    {
        Uri? sentUri = null;
        var (client, store) = BuildHandlerClient(new StubHandler(r => { sentUri = r.RequestUri; return Ok(); }));

        await client.GetAsync($"https://user:{FakeValue}@api.example.com/x?code=abc");

        Assert.Equal($"user:{FakeValue}", sentUri!.UserInfo);
        var record = Assert.Single(store.GetAll());
        Assert.Equal("https://[REDACTED]@api.example.com/x?code=[REDACTED]", record.RequestUri);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
