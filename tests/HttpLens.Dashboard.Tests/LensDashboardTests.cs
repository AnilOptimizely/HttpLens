using System.Net;
using System.Text.Json;
using HttpLens.Core.Configuration;
using HttpLens.Core.Extensions;
using HttpLens.Dashboard.Extensions;
using Lens.Abstractions;
using Lens.Core;
using Lens.Dashboard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace HttpLens.Dashboard.Tests;

public class LensDashboardTests
{
    private static async Task<IHost> StartAsync(
        string environment = "Development",
        Action<LensOptions>? configure = null,
        bool mapHttpLensToo = false,
        Action<HttpLensOptions>? configureHttp = null)
    {
        var host = new HostBuilder()
            .UseEnvironment(environment)
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddLens(configure);
                    services.AddHttpLens(configureHttp);
                    services.AddSingleton<ILensDiagnosticsContributor, LegacyContributor>();
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints =>
                    {
                        if (mapHttpLensToo)
                            endpoints.MapHttpLensDashboard();
                        endpoints.MapLens();
                    });
                });
            });
        return await host.StartAsync();
    }

    [Fact]
    public async Task Modules_ListsHttpModuleAndPlainContributors()
    {
        using var host = await StartAsync();
        var client = host.GetTestClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/lens/api/modules"));
        var modules = doc.RootElement.EnumerateArray().ToList();

        Assert.Equal(["http", "legacy"], modules.Select(m => m.GetProperty("id").GetString()));
        Assert.Equal("/_httplens", modules[0].GetProperty("dashboardUrl").GetString());
        Assert.Equal("42", modules[1].GetProperty("snapshot").GetProperty("data").GetProperty("Things").GetString());
    }

    [Fact]
    public async Task Shell_ServesHtmlWithBasePath_AndAutoMapsHttpLensDashboard()
    {
        using var host = await StartAsync(mapHttpLensToo: true);
        var client = host.GetTestClient();

        var html = await client.GetStringAsync("/lens");
        Assert.Contains("data-lens-base-path=\"/lens\"", html);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);
    }

    [Fact]
    public async Task EntriesAndExport_ReturnRecordedEntries()
    {
        using var host = await StartAsync();
        host.Services.GetRequiredService<ILensRecorder>().Record(new LensEntry("legacy", "event", "hello"));
        var client = host.GetTestClient();

        var page = await client.GetStringAsync("/lens/api/modules/legacy/entries");
        Assert.Contains("hello", page);

        var export = await client.GetAsync("/lens/api/export?module=legacy");
        var lines = (await export.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"format\":\"lens\"", lines[0]);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/lens/api/modules/legacy/entries")).StatusCode);
        Assert.Equal(0, host.Services.GetRequiredService<ILensRecorder>().Count("legacy"));
    }

    [Fact]
    public async Task OutsideAllowedEnvironment_MapsNothing()
    {
        using var host = await StartAsync("Production");
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/lens")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/lens/api/modules")).StatusCode);
    }

    [Fact]
    public async Task ApiKey_IsRequiredWhenConfigured()
    {
        using var host = await StartAsync(configure: o => o.ApiKey = "s3cret");
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/lens/api/modules")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/lens/api/modules?key=s3cret")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/lens/api/export?key=s3cret")).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, "/lens/api/modules");
        request.Headers.Add(LensEndpointRouteBuilderExtensions.ApiKeyHeaderName, "s3cret");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);

        // The shell is static HTML (like /_httplens); it reads ?key= client-side and sends it as a header.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/lens")).StatusCode);
    }

    [Fact]
    public async Task AutoMappedHttpLensDashboard_IsProtectedByLensGates()
    {
        using var host = await StartAsync(configure: o => o.ApiKey = "s3cret");
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/_httplens/api/traffic?key=s3cret")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/_httplens/hub/negotiate?negotiateVersion=1", null)).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, "/_httplens/api/traffic");
        request.Headers.Add("X-HttpLens-Key", "s3cret");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/_httplens/hub/negotiate?negotiateVersion=1&key=s3cret", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_httplens")).StatusCode);
    }

    [Fact]
    public async Task OutsideDevelopment_LensApiKeyProtectsAutoMappedHttpLensDashboard()
    {
        using var host = await StartAsync(
            "Production",
            o => { o.Environments = ["Production"]; o.ApiKey = "s3cret"; },
            configureHttp: o => o.AllowedEnvironments = ["Production"]);
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, "/_httplens/api/traffic");
        request.Headers.Add(LensEndpointRouteBuilderExtensions.ApiKeyHeaderName, "s3cret");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task OutsideDevelopment_WithoutAnyAuthentication_MapLensThrows()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(
            "Production",
            o => o.Environments = ["Production"],
            configureHttp: o => o.AllowedEnvironments = ["Production"]));
        Assert.Contains("without authentication", ex.Message);
    }

    [Theory]
    [InlineData("JwtLens", "jwt")]
    [InlineData("Acme.GcLens", "acme.gc")]
    [InlineData("Lens", "lens")]
    public void DeriveId_StripsLensSuffix(string packageId, string expected) =>
        Assert.Equal(expected, LensModuleRegistry.DeriveId(packageId));

    private sealed class LegacyContributor : ILensDiagnosticsContributor
    {
        public LensPackageMetadata Metadata { get; } = new("LegacyLens", "Legacy");

        public LensDiagnosticsSnapshot? GetLatestSnapshot() =>
            new(Metadata.PackageId) { Data = new() { ["Things"] = "42" } };
    }
}
