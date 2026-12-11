using System.Net;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using HttpLens.Core.Configuration;
using HttpLens.Core.Interceptors;
using HttpLens.Core.Storage;
using Microsoft.Extensions.Options;

BenchmarkSwitcher.FromAssembly(typeof(HandlerOverheadBenchmarks).Assembly).Run(args);

/// <summary>
/// Measures the per-request overhead HttpLensDelegatingHandler adds on top of an in-memory inner handler
/// (no network), so the numbers isolate capture cost.
/// </summary>
[MemoryDiagnoser]
public class HandlerOverheadBenchmarks
{
    private const string JsonBody = """{"id":42,"name":"widget","access_token":"abc.def.ghi","items":[1,2,3,4,5]}""";

    private HttpMessageInvoker _baseline = null!;
    private HttpMessageInvoker _disabled = null!;
    private HttpMessageInvoker _enabledNoBodies = null!;
    private HttpMessageInvoker _enabledWithBodies = null!;

    [GlobalSetup]
    public void Setup()
    {
        _baseline = new HttpMessageInvoker(new StubHandler());
        _disabled = Create(o => o.IsEnabled = false);
        _enabledNoBodies = Create(o => { o.CaptureRequestBody = false; o.CaptureResponseBody = false; });
        _enabledWithBodies = Create(_ => { });
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _baseline.Dispose();
        _disabled.Dispose();
        _enabledNoBodies.Dispose();
        _enabledWithBodies.Dispose();
    }

    [Benchmark(Baseline = true, Description = "No HttpLens handler")]
    public Task<string> Baseline() => SendAsync(_baseline);

    [Benchmark(Description = "Capture disabled (IsEnabled = false)")]
    public Task<string> CaptureDisabled() => SendAsync(_disabled);

    [Benchmark(Description = "Capture enabled, bodies off")]
    public Task<string> CaptureEnabledNoBodies() => SendAsync(_enabledNoBodies);

    [Benchmark(Description = "Capture enabled, bodies on")]
    public Task<string> CaptureEnabledWithBodies() => SendAsync(_enabledWithBodies);

    private static async Task<string> SendAsync(HttpMessageInvoker invoker)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/orders?page=1")
        {
            Content = new StringContent(JsonBody, Encoding.UTF8, "application/json"),
        };
        using var response = await invoker.SendAsync(request, CancellationToken.None);
        return await response.Content.ReadAsStringAsync();
    }

    private static HttpMessageInvoker Create(Action<HttpLensOptions> configure)
    {
        var options = new HttpLensOptions { MaxStoredRecords = 1_000 };
        configure(options);
        var store = new InMemoryTrafficStore(Options.Create(options));
        var handler = new HttpLensDelegatingHandler(store, new StaticOptionsMonitor(options))
        {
            InnerHandler = new StubHandler(),
        };
        return new HttpMessageInvoker(handler);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonBody, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            });
    }

    private sealed class StaticOptionsMonitor(HttpLensOptions value) : IOptionsMonitor<HttpLensOptions>
    {
        public HttpLensOptions CurrentValue => value;
        public HttpLensOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<HttpLensOptions, string?> listener) => null;
    }
}
