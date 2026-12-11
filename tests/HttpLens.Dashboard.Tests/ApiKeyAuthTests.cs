using HttpLens.Core.Models;
using HttpLens.Core.Storage;
using HttpLens.Dashboard.Tests.Helpers;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using Xunit;

namespace HttpLens.Dashboard.Tests;

/// <summary>
/// API Key Authentication tests.
/// Verifies that when ApiKey is configured, all HttpLens routes require authentication
/// via X-HttpLens-Key header or ?key= query parameter.
/// Also verifies non-HttpLens routes are not affected and that removing the key (dev mode)
/// allows unrestricted access.
/// </summary>
public class ApiKeyAuthTests
{
    private const string TestApiKey = "test-secret-key-2026";

    /// <summary>Test: SPA shell is static and contains no data, so it is served without a key (the API is still gated).</summary>
    [Fact]
    public async Task Dashboard_NoKey_ShellServedButApiRequiresKey()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_httplens")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/_httplens/api/traffic")).StatusCode);
    }

    /// <summary>Test: Dashboard with correct key in query → 200.</summary>
    [Fact]
    public async Task Dashboard_CorrectKeyInQuery_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.GetAsync($"/_httplens?key={TestApiKey}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Test: Dashboard shell with a wrong ?key= is still served; the SPA's API calls will fail with 401.</summary>
    [Fact]
    public async Task Dashboard_WrongKey_ShellServedButApiRejectsKey()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_httplens?key=wrong-key")).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/_httplens/api/traffic");
        request.Headers.Add("X-HttpLens-Key", "wrong-key");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
    }

    /// <summary>Test: API with correct X-HttpLens-Key header → 200.</summary>
    [Fact]
    public async Task Api_CorrectHeader_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-HttpLens-Key", TestApiKey);

        var response = await client.GetAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Test: API with wrong header value → 401.</summary>
    [Fact]
    public async Task Api_WrongHeader_Returns401()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-HttpLens-Key", "wrong");

        var response = await client.GetAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Test: API with no header → 401.</summary>
    [Fact]
    public async Task Api_NoHeader_Returns401()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Test: Export curl with correct header → 200.</summary>
    [Fact]
    public async Task Api_ExportCurl_CorrectHeader_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var store = host.Services.GetRequiredService<ITrafficStore>();
        store.Add(new HttpTrafficRecord
        {
            RequestMethod = "GET",
            RequestUri = "https://example.com/test"
        });
        var recordId = store.GetAll()[0].Id;

        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-HttpLens-Key", TestApiKey);

        var response = await client.GetAsync($"/_httplens/api/traffic/{recordId}/export/curl");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("curl", body);
    }

    /// <summary>Test: DELETE with correct header → 204.</summary>
    [Fact]
    public async Task Api_DeleteTraffic_CorrectHeader_Returns204()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var store = host.Services.GetRequiredService<ITrafficStore>();
        store.Add(new HttpTrafficRecord { RequestMethod = "GET" });

        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-HttpLens-Key", TestApiKey);

        var response = await client.DeleteAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(store.GetAll());
    }

    /// <summary>Test: DELETE without key → 401.</summary>
    [Fact]
    public async Task Api_DeleteTraffic_NoKey_Returns401()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.DeleteAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Test (A5): the REST API no longer accepts the key via ?key= — it would leak into logs and history.</summary>
    [Fact]
    public async Task Api_CorrectQueryKey_Returns401()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.GetAsync($"/_httplens/api/traffic?key={TestApiKey}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Test: API with wrong ?key= → 401.</summary>
    [Fact]
    public async Task Api_WrongQueryKey_Returns401()
    {
        using var host =await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/_httplens/api/traffic?key=wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Test: App route not affected by API key.</summary>
    [Fact]
    public async Task AppRoute_WithApiKeyConfigured_NotAffected()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey, addSampleEndpoint: true);
        var client = host.GetTestClient();

        // No API key header — app routes should work
        var response = await client.GetAsync("/api/weather");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Test: Another app route not affected.</summary>
    [Fact]
    public async Task AnotherAppRoute_WithApiKeyConfigured_NotAffected()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey, addSampleEndpoint: true);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Test: Dashboard loads without auth when no API key configured.</summary>
    [Fact]
    public async Task Dashboard_NoApiKey_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(apiKey: null);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/_httplens");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Test: API works without auth when no API key configured.</summary>
    [Fact]
    public async Task Api_NoApiKey_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(apiKey: null);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Correct header overrides wrong query key.</summary>
    [Fact]
    public async Task Api_CorrectHeaderOverridesWrongQuery_Returns200()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-HttpLens-Key", TestApiKey);

        var response = await client.GetAsync("/_httplens/api/traffic?key=wrong");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>401 response has JSON error body.</summary>
    [Fact]
    public async Task Api_Unauthorized_ReturnsJsonErrorBody()
    {
        using var host = await CreateHostHelper.CreateHostWithApiKey(TestApiKey);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/_httplens/api/traffic");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("error", body);
        Assert.Contains("API key", body, StringComparison.OrdinalIgnoreCase);
    } 
}
