using System.Text.Json;
using HttpLens.Core.Extensions;
using JwtLens.Extensions;
using Lens.Dashboard;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace JwtLens.Regression.Tests;

/// <summary>The published JwtLens package appears in the unified /lens dashboard without any JwtLens changes.</summary>
public class UnifiedDashboardTests
{
    [Fact]
    public async Task JwtLens_AppearsAsTabNextToHttp()
    {
        using var host = await new HostBuilder()
            .UseEnvironment("Development")
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddHttpLens();
                    services.AddJwtLens();
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapLens());
                });
            })
            .StartAsync();

        using var doc = JsonDocument.Parse(await host.GetTestClient().GetStringAsync("/lens/api/modules"));
        var ids = doc.RootElement.EnumerateArray().Select(m => m.GetProperty("id").GetString()).ToList();

        Assert.Contains("http", ids);
        Assert.Contains("jwt", ids);
    }
}
