using System.Net;
using System.Text.Json;
using HttpLens.Core.Configuration;
using HttpLens.Core.Extensions;
using HttpLens.Core.Models;
using HttpLens.Core.Storage;
using HttpLens.Dashboard.Extensions;
using HttpLens.Dashboard.Middleware;
using Lens.Abstractions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using Xunit;

namespace HttpLens.Dashboard.Tests;

/// <summary>Tests for HttpLens 2.0 dashboard hardening, the Lens family endpoint and the .http export.</summary>
public class DashboardHardeningTests
{
    private const string Key = "dashboard-test-key";

    private sealed class FakeLens(LensPackageMetadata metadata, Func<LensDiagnosticsSnapshot?> snapshot) : ILensDiagnosticsContributor
    {
        public LensPackageMetadata Metadata { get; } = metadata;
        public LensDiagnosticsSnapshot? GetLatestSnapshot() => snapshot();
    }

    private static async Task<IHost> StartHost(
        string environment,
        Action<HttpLensOptions>? configure = null,
        Action<IServiceCollection>? services = null,
        Action<IEndpointRouteBuilder>? map = null)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.UseEnvironment(environment);
                web.ConfigureServices(s =>
                {
                    s.AddHttpLens(configure);
                    s.AddSignalR();
                    s.AddRouting();
                    services?.Invoke(s);
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(ep =>
                    {
                        if (map is null)
                            ep.MapHttpLensDashboard();
                        else
                            map(ep);
                    });
                });
            })
            .Build();

        await host.StartAsync();
        return host;
    }

    // ── A2: no unauthenticated dashboard outside Development ──────────────────

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task MapDashboard_AllowedOutsideDevelopmentWithoutAuth_ThrowsAtStartup(string environment)
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartHost(environment, o => o.AllowAllEnvironments = true));

        Assert.Contains(nameof(HttpLensOptions.ApiKey), ex.Message);
    }

    [Fact]
    public async Task MapDashboard_AllowedOutsideDevelopmentWithApiKey_Starts()
    {
        using var host = await StartHost("Production", o =>
        {
            o.AllowedEnvironments = ["Production"];
            o.ApiKey = Key;
        });
        var client = host.GetTestClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/_httplens/api/traffic");
        request.Headers.Add(ApiKeyValidator.HeaderName, Key);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task MapDashboard_ProductionNotAllowed_MapsNothingAndDoesNotThrow()
    {
        using var host = await StartHost("Production");
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_httplens")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/_httplens/api/traffic")).StatusCode);
    }

    // ── A5: header-only API key for REST, query key for the hub ───────────────

    [Fact]
    public async Task Api_RejectsQueryKey_ButHubNegotiateAcceptsIt()
    {
        using var host = await StartHost("Development", o => o.ApiKey = Key);
        var client = host.GetTestClient();

        var api = await client.GetAsync($"/_httplens/api/traffic?key={Key}");
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);

        var negotiate = await client.PostAsync($"/_httplens/hub/negotiate?negotiateVersion=1&key={Key}", null);
        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);

        var negotiateNoKey = await client.PostAsync("/_httplens/hub/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, negotiateNoKey.StatusCode);
    }

    [Fact]
    public async Task Api_DeleteTraffic_RequiresKey()
    {
        using var host = await StartHost("Development", o => o.ApiKey = Key);
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/_httplens/api/traffic")).StatusCode);
    }

    private sealed class MutableOptionsMonitor(HttpLensOptions value) : IOptionsMonitor<HttpLensOptions>
    {
        public HttpLensOptions CurrentValue { get; set; } = value;
        public HttpLensOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<HttpLensOptions, string?> listener) => null;
    }

    [Fact]
    public async Task ReloadRemovingApiKeyOutsideDevelopment_FailsClosed()
    {
        var monitor = new MutableOptionsMonitor(new HttpLensOptions { AllowedEnvironments = ["Production"], ApiKey = Key });
        using var host = await StartHost(
            "Production",
            o => { o.AllowedEnvironments = ["Production"]; o.ApiKey = Key; },
            services: s => s.AddSingleton<IOptionsMonitor<HttpLensOptions>>(monitor));
        var client = host.GetTestClient();

        monitor.CurrentValue = new HttpLensOptions { AllowedEnvironments = ["Production"], ApiKey = null };

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/_httplens/api/traffic")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/_httplens/hub/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [Fact]
    public async Task ReloadRemovingApiKeyInDevelopment_StaysOpen()
    {
        var monitor = new MutableOptionsMonitor(new HttpLensOptions { ApiKey = Key });
        using var host = await StartHost(
            "Development",
            o => o.ApiKey = Key,
            services: s => s.AddSingleton<IOptionsMonitor<HttpLensOptions>>(monitor));

        monitor.CurrentValue = new HttpLensOptions();

        Assert.Equal(HttpStatusCode.OK, (await host.GetTestClient().GetAsync("/_httplens/api/traffic")).StatusCode);
    }

    [Fact]
    public async Task Hub_DirectWebSocketConnectWithoutKey_IsRejected()
    {
        using var host = await StartHost("Development", o => o.ApiKey = Key);
        var server = host.GetTestServer();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            server.CreateWebSocketClient().ConnectAsync(new Uri(server.BaseAddress, "_httplens/hub?id=abc"), CancellationToken.None));

        Assert.Contains("401", ex.Message);
    }

    [Theory]
    [InlineData("secret", "secret", true)]
    [InlineData("secret", "Secret", false)]
    [InlineData("secret", "secret2", false)]
    [InlineData(null, "secret", false)]
    [InlineData("", "secret", false)]
    public void KeysMatch_ComparesExactly(string? provided, string expected, bool match)
    {
        Assert.Equal(match, ApiKeyValidator.KeysMatch(provided, expected));
    }

    // ── R10: path defaults from options ───────────────────────────────────────

    [Fact]
    public async Task MapDashboard_WithoutPath_UsesDashboardPathOption()
    {
        using var host = await StartHost("Development", o => o.DashboardPath = "/diagnostics/http");
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/diagnostics/http/api/traffic")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);
    }

    [Fact]
    public async Task MapDashboard_ExplicitPath_OverridesOption()
    {
        using var host = await StartHost(
            "Development",
            o => o.DashboardPath = "/diagnostics/http",
            map: ep => ep.MapHttpLensDashboard("/custom"));
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/custom/api/traffic")).StatusCode);
    }

    // ── C1: /api/lenses ───────────────────────────────────────────────────────

    [Fact]
    public async Task Lenses_NoContributors_ReturnsEmptyArray()
    {
        using var host = await StartHost("Development");

        var json = await host.GetTestClient().GetStringAsync("/_httplens/api/lenses");

        Assert.Equal("[]", json);
    }

    [Fact]
    public async Task Lenses_ReturnsMetadataSnapshotAndErrorPerContributor()
    {
        var timestamp = new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);
        using var host = await StartHost("Development", services: s =>
        {
            s.AddSingleton<ILensDiagnosticsContributor>(new FakeLens(
                new LensPackageMetadata("JwtLens", "JWT Lens") { Version = "0.2.0", Description = "JWT diagnostics" },
                () => new LensDiagnosticsSnapshot("JwtLens")
                {
                    Timestamp = timestamp,
                    EventCount = 3,
                    Data = new() { ["tokensValidated"] = "3" },
                }));
            s.AddSingleton<ILensDiagnosticsContributor>(new FakeLens(
                new LensPackageMetadata("BrokenLens", "Broken"),
                () => throw new InvalidOperationException("boom")));
            s.AddSingleton<ILensDiagnosticsContributor>(new FakeLens(
                new LensPackageMetadata("IdleLens", "Idle"),
                () => null));
        });

        using var doc = JsonDocument.Parse(await host.GetTestClient().GetStringAsync("/_httplens/api/lenses"));
        var lenses = doc.RootElement.EnumerateArray().ToList();

        Assert.Equal(3, lenses.Count);

        var jwt = lenses[0];
        Assert.Equal("JwtLens", jwt.GetProperty("metadata").GetProperty("packageId").GetString());
        Assert.Equal("JWT Lens", jwt.GetProperty("metadata").GetProperty("displayName").GetString());
        Assert.Equal("0.2.0", jwt.GetProperty("metadata").GetProperty("version").GetString());
        Assert.Equal(3, jwt.GetProperty("snapshot").GetProperty("eventCount").GetInt64());
        Assert.Equal("3", jwt.GetProperty("snapshot").GetProperty("data").GetProperty("tokensValidated").GetString());
        Assert.Equal(JsonValueKind.Null, jwt.GetProperty("error").ValueKind);

        var broken = lenses[1];
        Assert.Equal(JsonValueKind.Null, broken.GetProperty("snapshot").ValueKind);
        Assert.Equal("InvalidOperationException", broken.GetProperty("error").GetString());
        Assert.DoesNotContain("boom", broken.GetRawText());

        Assert.Equal(JsonValueKind.Null, lenses[2].GetProperty("snapshot").ValueKind);
    }

    [Fact]
    public async Task Lenses_SerializesSectionsAndDetailsPath()
    {
        using var host = await StartHost("Development", services: s =>
        {
            s.AddSingleton<ILensDiagnosticsContributor>(new FakeLens(
                new LensPackageMetadata("AuthLens", "Auth Lens") { DetailsPath = "authlens" },
                () => new LensDiagnosticsSnapshot("AuthLens")
                {
                    Sections = [new LensSection("Schemes", ["Name", "Handler"], [["Bearer", "JwtBearerHandler"]])],
                }));
            s.AddSingleton<ILensDiagnosticsContributor>(new FakeLens(
                new LensPackageMetadata("PlainLens", "Plain"),
                () => new LensDiagnosticsSnapshot("PlainLens")));
        });

        using var doc = JsonDocument.Parse(await host.GetTestClient().GetStringAsync("/_httplens/api/lenses"));
        var lenses = doc.RootElement.EnumerateArray().ToList();

        Assert.Equal("authlens", lenses[0].GetProperty("metadata").GetProperty("detailsPath").GetString());
        var section = lenses[0].GetProperty("snapshot").GetProperty("sections")[0];
        Assert.Equal("Schemes", section.GetProperty("title").GetString());
        Assert.Equal("Handler", section.GetProperty("columns")[1].GetString());
        Assert.Equal("JwtBearerHandler", section.GetProperty("rows")[0][1].GetString());

        Assert.Equal(JsonValueKind.Null, lenses[1].GetProperty("metadata").GetProperty("detailsPath").ValueKind);
        Assert.Equal(JsonValueKind.Null, lenses[1].GetProperty("snapshot").GetProperty("sections").ValueKind);
    }

    [Fact]
    public async Task Lenses_RequiresApiKeyHeader()
    {
        using var host = await StartHost("Development", o => o.ApiKey = Key);

        var response = await host.GetTestClient().GetAsync("/_httplens/api/lenses");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── D3: .http export ──────────────────────────────────────────────────────

    [Fact]
    public async Task ExportHttp_ReturnsHttpFileForRecord()
    {
        using var host = await StartHost("Development");
        var record = new HttpTrafficRecord
        {
            RequestMethod = "GET",
            RequestUri = "https://api.example.com/items?page=1",
            RequestHeaders = new() { ["Accept"] = ["application/json"] },
        };
        host.Services.GetRequiredService<ITrafficStore>().Add(record);

        var response = await host.GetTestClient().GetAsync($"/_httplens/api/traffic/{record.Id}/export/http");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("GET https://api.example.com/items?page=1 HTTP/1.1", body);
        Assert.Contains("Accept: application/json", body);
    }

    [Fact]
    public async Task ExportHttp_UnknownId_Returns404()
    {
        using var host = await StartHost("Development");

        var response = await host.GetTestClient().GetAsync($"/_httplens/api/traffic/{Guid.NewGuid()}/export/http");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
