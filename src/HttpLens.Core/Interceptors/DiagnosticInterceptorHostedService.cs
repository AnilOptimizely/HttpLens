using HttpLens.Core.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.Interceptors;

/// <summary>
/// Hosted service that manages the <see cref="DiagnosticInterceptor"/> lifecycle.
/// Starts listening on application start (only in allowed environments) and disposes on shutdown.
/// </summary>
/// <param name="interceptor">The diagnostic interceptor to manage.</param>
/// <param name="optionsMonitor">HttpLens configuration monitor.</param>
/// <param name="environment">The hosting environment, when registered.</param>
internal sealed class DiagnosticInterceptorHostedService(
    DiagnosticInterceptor interceptor,
    IOptionsMonitor<HttpLensOptions> optionsMonitor,
    IHostEnvironment? environment = null) : IHostedService
{
    private readonly DiagnosticInterceptor _interceptor = interceptor;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (HttpLensEnvironment.IsAllowed(optionsMonitor.CurrentValue, environment))
            _interceptor.Start();

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _interceptor.Dispose();
        return Task.CompletedTask;
    }
}
