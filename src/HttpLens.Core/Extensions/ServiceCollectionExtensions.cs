using HttpLens.Core.Configuration;
using HttpLens.Core.Interceptors;
using HttpLens.Core.LensIntegration;
using Lens.Abstractions;
using Lens.Core;
using HttpLens.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.Extensions;

/// <summary>Registers HttpLens services into the DI container.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the HttpLens traffic store, delegating handler, and wires the handler
    /// to every <c>HttpClient</c> registered via <c>IHttpClientFactory</c>.
    /// Also registers the shared Lens host (<see cref="LensServiceCollectionExtensions.AddLens"/>) and the
    /// <c>http</c> module, so captured traffic appears in the unified <c>/lens</c> dashboard and Lens exporters.
    /// Capture is only active when the registered <see cref="IHostEnvironment"/> is allowed by
    /// <see cref="HttpLensOptions.AllowedEnvironments"/> (Development when empty) or
    /// <see cref="HttpLensOptions.AllowAllEnvironments"/> is set. Without an <see cref="IHostEnvironment"/>,
    /// nothing is captured unless <see cref="HttpLensOptions.AllowAllEnvironments"/> is set.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional callback to customise <see cref="HttpLensOptions"/>.</param>
    public static IServiceCollection AddHttpLens(
        this IServiceCollection services,
        Action<HttpLensOptions>? configure = null)
    {
        if (configure is not null)
            services.Configure(configure);

        TryAddSignalR(services);
        services.AddSingleton<InMemoryTrafficStore>();
        services.AddSingleton<SqliteTrafficStore>();
        services.AddSingleton<ITrafficStore>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<HttpLensOptions>>();
            return options.Value.EnableSqlitePersistence
                ? sp.GetRequiredService<SqliteTrafficStore>()
                : sp.GetRequiredService<InMemoryTrafficStore>();
        });
        services.AddTransient<HttpLensDelegatingHandler>();
        TryAddHttpContextAccessor(services);
        services.TryAddSingleton(sp => new InboundRequestPathResolver(sp));

        // Auto-attach to every named/typed HttpClient registered via IHttpClientFactory,
        // but only when the hosting environment is allowed (Development by default).
        services.ConfigureAll<HttpClientFactoryOptions>(factoryOptions =>
        {
            factoryOptions.HttpMessageHandlerBuilderActions.Add(builder =>
            {
                var options = builder.Services.GetRequiredService<IOptionsMonitor<HttpLensOptions>>().CurrentValue;
                if (!HttpLensEnvironment.IsAllowed(options, builder.Services.GetService<IHostEnvironment>()))
                    return;

                var handler = builder.Services.GetRequiredService<HttpLensDelegatingHandler>();
                handler.ClientName = string.IsNullOrEmpty(builder.Name) ? "(unnamed)" : builder.Name;
                handler.InboundRequestPathResolver = builder.Services.GetService<InboundRequestPathResolver>();
                builder.AdditionalHandlers.Add(handler);
            });
        });

        // Process-wide interception via DiagnosticListener for manually-newed HttpClient instances.
        services.AddSingleton<DiagnosticInterceptor>();
        services.AddHostedService<DiagnosticInterceptorHostedService>();
        TryAddTrafficHubNotifier(services);

        // Shared Lens host integration.
        services.AddLens();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILensModule, HttpLensModule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, HttpLensRecorderBridge>());

        return services;
    }

    /// <summary>
    /// Adds the HttpLens traffic store, delegating handler, and wires the handler
    /// to every <c>HttpClient</c> registered via <c>IHttpClientFactory</c>.
    /// HttpLens is only registered when <paramref name="environment"/> is allowed by
    /// <see cref="HttpLensOptions.AllowedEnvironments"/> (Development when empty) or
    /// <see cref="HttpLensOptions.AllowAllEnvironments"/> is set.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="environment">The current hosting environment used to check <see cref="HttpLensOptions.AllowedEnvironments"/>.</param>
    /// <param name="configure">Optional callback to customise <see cref="HttpLensOptions"/>.</param>
    public static IServiceCollection AddHttpLens(
        this IServiceCollection services,
        IHostEnvironment environment,
        Action<HttpLensOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var tempOptions = new HttpLensOptions();
        configure?.Invoke(tempOptions);

        if (!HttpLensEnvironment.IsAllowed(tempOptions, environment))
            return services;

        return services.AddHttpLens(configure);
    }

    private static void TryAddHttpContextAccessor(IServiceCollection services)
    {
        const string extensionsTypeName = "Microsoft.Extensions.DependencyInjection.HttpServiceCollectionExtensions, Microsoft.AspNetCore.Http";
        var method = Type.GetType(extensionsTypeName, throwOnError: false)?
            .GetMethod("AddHttpContextAccessor", [typeof(IServiceCollection)]);
        if (method is null)
            return;

        try
        {
            _ = method.Invoke(null, [services]);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"HttpLens: failed to invoke AddHttpContextAccessor(IServiceCollection): {ex}");
        }
    }

    private static void TryAddTrafficHubNotifier(IServiceCollection services)
    {
        const string typeName = "HttpLens.Dashboard.Hubs.TrafficHubNotifier, HttpLens.Dashboard";
        var notifierType = Type.GetType(typeName, throwOnError: false);
        if (notifierType is null || !typeof(IHostedService).IsAssignableFrom(notifierType))
            return;

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton(typeof(IHostedService), notifierType));
    }

    private static void TryAddSignalR(IServiceCollection services)
    {
        const string extensionsTypeName = "Microsoft.Extensions.DependencyInjection.SignalRDependencyInjectionExtensions, Microsoft.AspNetCore.SignalR";
        var extensionsType = Type.GetType(extensionsTypeName, throwOnError: false);
        if (extensionsType is null)
            return;

        var addSignalRMethod = extensionsType?
            .GetMethod("AddSignalR", [typeof(IServiceCollection)]);
        if (addSignalRMethod is null)
        {
            System.Diagnostics.Trace.WriteLine("HttpLens: SignalR extensions type was found, but AddSignalR(IServiceCollection) was not found.");
            return;
        }

        try
        {
            _ = addSignalRMethod.Invoke(null, [services]);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"HttpLens: failed to invoke AddSignalR(IServiceCollection): {ex}");
        }
    }
}
