using System.Text.Json;
using HttpLens.Core.Extensions;
using HttpLens.Core.LensIntegration;
using HttpLens.Core.Models;
using HttpLens.Core.Storage;
using Lens.Abstractions;
using Lens.Core;
using Lens.Core.Exporters;
using Lens.Tool;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace HttpLens.Core.Tests;

public class LensHostTests
{
    // Built at runtime so secret scanners don't flag a fake credential.
    private static readonly string FakeAuthorizationValue = string.Join(" ", "Bearer", new string('x', 16));

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider BuildProvider(string environment = "Development", Action<LensOptions>? configure = null, Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(environment));
        services.AddLens(configure);
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Recorder_IsInactiveOutsideAllowedEnvironments_AndRecordsNothing()
    {
        using var sp = BuildProvider("Production");
        var recorder = sp.GetRequiredService<ILensRecorder>();

        recorder.Record(new LensEntry("jwt", "validation", "ok"));

        Assert.False(recorder.IsActive);
        Assert.Equal(0, recorder.Count());
    }

    [Fact]
    public void Recorder_WildcardEnvironment_IsActiveEverywhere()
    {
        using var sp = BuildProvider("Production", o => o.Environments = ["*"]);
        Assert.True(sp.GetRequiredService<ILensRecorder>().IsActive);
    }

    [Fact]
    public void InMemoryStorage_EvictsPerModule_AndQueriesNewestFirst()
    {
        using var sp = BuildProvider(configure: o => o.Storage = LensStorage.InMemory(maxEntries: 2));
        var recorder = sp.GetRequiredService<ILensRecorder>();

        for (var i = 0; i < 3; i++)
            recorder.Record(new LensEntry("http", "request", $"http-{i}"));
        recorder.Record(new LensEntry("jwt", "validation", "jwt-0"));

        Assert.Equal(["http-2", "http-1"], recorder.Query("http").Select(e => e.Summary));
        Assert.Equal(1, recorder.Count("jwt"));
        Assert.Equal(3, recorder.Count());
    }

    [Fact]
    public void Recorder_RedactsSensitiveDataKeys()
    {
        using var sp = BuildProvider(configure: o => o.SensitiveKeys.Add("x-tenant-secret"));
        var recorder = sp.GetRequiredService<ILensRecorder>();

        recorder.Record(new LensEntry("jwt", "validation", "ok")
        {
            Data = new Dictionary<string, string?> { ["access_token"] = "abc", ["X-Tenant-Secret"] = "s", ["sub"] = "user-1" }
        });

        var data = recorder.Query("jwt").Single().Data;
        Assert.Equal("[REDACTED]", data["access_token"]);
        Assert.Equal("[REDACTED]", data["X-Tenant-Secret"]);
        Assert.Equal("user-1", data["sub"]);
    }

    [Fact]
    public void SqliteStorage_PersistsAcrossRecorders()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lens-{Guid.NewGuid():N}.db");
        try
        {
            var entry = new LensEntry("http", "request", "GET /") { Duration = TimeSpan.FromMilliseconds(5) };
            using (var sp = BuildProvider(configure: o => o.Storage = LensStorage.Sqlite(path)))
                sp.GetRequiredService<ILensRecorder>().Record(entry);

            using var sp2 = BuildProvider(configure: o => o.Storage = LensStorage.Sqlite(path));
            var loaded = sp2.GetRequiredService<ILensRecorder>().GetById(entry.Id);

            Assert.NotNull(loaded);
            Assert.Equal("GET /", loaded.Summary);
            Assert.Equal(TimeSpan.FromMilliseconds(5), loaded.Duration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportService_DeliversRecordedEntriesToExporters()
    {
        var exporter = new CollectingExporter();
        using var sp = BuildProvider(extra: s => s.AddLens().AddExporter(exporter));
        var service = sp.GetServices<IHostedService>().OfType<LensExportService>().Single();
        await service.StartAsync(CancellationToken.None);

        sp.GetRequiredService<ILensRecorder>().Record(new LensEntry("jwt", "validation", "ok"));
        await exporter.Received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("ok", Assert.Single(exporter.Entries).Summary);
    }

    [Fact]
    public async Task ExportService_SurvivesFailingExporter()
    {
        var good = new CollectingExporter();
        using var sp = BuildProvider(extra: s => s.AddLens().AddExporter(new ThrowingExporter()).AddExporter(good));
        var service = sp.GetServices<IHostedService>().OfType<LensExportService>().Single();
        await service.StartAsync(CancellationToken.None);

        sp.GetRequiredService<ILensRecorder>().Record(new LensEntry("jwt", "validation", "ok"));
        await good.Received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Single(good.Entries);
    }

    [Fact]
    public async Task ExportService_FlushesQueuedEntriesOnStop()
    {
        var exporter = new CollectingExporter { Delay = TimeSpan.FromMilliseconds(20) };
        using var sp = BuildProvider(extra: s => s.AddLens().AddExporter(exporter));
        var service = sp.GetServices<IHostedService>().OfType<LensExportService>().Single();
        await service.StartAsync(CancellationToken.None);

        var recorder = sp.GetRequiredService<ILensRecorder>();
        for (var i = 0; i < 250; i++)
            recorder.Record(new LensEntry("jwt", "validation", $"e{i}"));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(250, exporter.Entries.Count);
    }

    [Fact]
    public async Task JsonFileExporter_WritesReadableLensFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lens-{Guid.NewGuid():N}.lens");
        try
        {
            var exporter = new JsonFileLensExporter(path);
            await exporter.ExportAsync([new LensEntry("http", "request", "a")], default);
            await exporter.ExportAsync([new LensEntry("jwt", "validation", "b") { Severity = LensSeverity.Error }], default);

            var (header, entries) = await LensFile.ReadAsync(path);

            Assert.Equal(LensFile.FormatVersion, header.Version);
            Assert.Equal(["a", "b"], entries.Select(e => e.Summary));
            Assert.Equal(LensSeverity.Error, entries[1].Severity);
            Assert.Single(File.ReadLines(path), l => l.Contains("\"format\":\"lens\""));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SeqExporter_ProducesClefWithLevelAndTrace()
    {
        var traceId = new string('a', 32);
        var json = SeqLensExporter.ToClef(new LensEntry("http", "request", "GET /") { Severity = LensSeverity.Warning, CorrelationId = traceId });

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Warning", doc.RootElement.GetProperty("@l").GetString());
        Assert.Equal(traceId, doc.RootElement.GetProperty("@tr").GetString());
        Assert.Equal("http", doc.RootElement.GetProperty("LensModule").GetString());
    }

    [Fact]
    public void AddHttpLens_RegistersHttpModuleAndHost()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment("Development"));
        services.AddHttpLens();
        services.AddHttpLens();
        using var sp = services.BuildServiceProvider();

        var module = Assert.Single(sp.GetServices<ILensModule>());
        Assert.Equal("http", module.Id);
        Assert.Equal("/_httplens", module.DashboardUrl);
        Assert.Single(sp.GetServices<IHostedService>().OfType<HttpLensRecorderBridge>());
        Assert.True(sp.GetRequiredService<ILensRecorder>().IsActive);
    }

    [Fact]
    public async Task Bridge_MirrorsTrafficWithFullRedaction()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment("Development"));
        services.AddHttpLens();
        using var sp = services.BuildServiceProvider();
        var bridge = sp.GetServices<IHostedService>().OfType<HttpLensRecorderBridge>().Single();
        await bridge.StartAsync(default);

        sp.GetRequiredService<ITrafficStore>().Add(new HttpTrafficRecord
        {
            RequestMethod = "POST",
            RequestUri = "https://api.test/login?api_key=secret&page=2",
            RequestHeaders = new() { ["Authorization"] = [FakeAuthorizationValue], ["Accept"] = ["application/json"] },
            RequestBody = """{"user":"bob","password":"hunter2"}""",
            ResponseStatusCode = 503,
            TraceId = "trace-1"
        });

        var entry = Assert.Single(sp.GetRequiredService<ILensRecorder>().Query("http"));
        var payload = Assert.IsType<HttpTrafficRecord>(entry.Payload);
        Assert.Equal(LensSeverity.Error, entry.Severity);
        Assert.Equal("trace-1", entry.CorrelationId);
        Assert.DoesNotContain("secret", entry.Summary);
        Assert.Contains("page=2", payload.RequestUri);
        Assert.Equal(new[] { "[REDACTED]" }, payload.RequestHeaders["Authorization"]);
        Assert.Equal(new[] { "application/json" }, payload.RequestHeaders["Accept"]);
        Assert.DoesNotContain("hunter2", payload.RequestBody);
        Assert.Contains("bob", payload.RequestBody);
    }

    [Fact]
    public async Task Tool_ConvertsHttpEntriesToHar_AndSummarises()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment("Development"));
        services.AddHttpLens();
        using var sp = services.BuildServiceProvider();
        var bridge = sp.GetServices<IHostedService>().OfType<HttpLensRecorderBridge>().Single();
        var entry = bridge.ToEntry(new HttpTrafficRecord { RequestMethod = "GET", RequestUri = "https://api.test/items", ResponseStatusCode = 200, IsSuccess = true });

        var path = Path.Combine(Path.GetTempPath(), $"lens-{Guid.NewGuid():N}.lens");
        try
        {
            await new JsonFileLensExporter(path).ExportAsync([entry, new LensEntry("jwt", "validation", "ok")], default);

            var stdout = new StringWriter();
            Assert.Equal(0, await LensCli.RunAsync(["convert", path, "--to", "har"], stdout, TextWriter.Null));
            using var har = JsonDocument.Parse(stdout.ToString());
            var harEntry = Assert.Single(har.RootElement.GetProperty("log").GetProperty("entries").EnumerateArray());
            Assert.Equal("https://api.test/items", harEntry.GetProperty("request").GetProperty("url").GetString());

            stdout = new StringWriter();
            Assert.Equal(0, await LensCli.RunAsync(["summary", path], stdout, TextWriter.Null));
            Assert.Contains("2 entries", stdout.ToString());
            Assert.Contains("jwt", stdout.ToString());

            Assert.Equal(2, await LensCli.RunAsync(["summary", path + ".missing"], TextWriter.Null, TextWriter.Null));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class CollectingExporter : ILensExporter
    {
        public List<LensEntry> Entries { get; } = [];
        public TaskCompletionSource Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TimeSpan Delay { get; init; }
        public string Name => "collect";

        public async Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, cancellationToken);
            lock (Entries)
                Entries.AddRange(entries);
            Received.TrySetResult();
        }
    }

    private sealed class ThrowingExporter : ILensExporter
    {
        public string Name => "throws";
        public Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken) => throw new InvalidOperationException("boom");
    }
}
