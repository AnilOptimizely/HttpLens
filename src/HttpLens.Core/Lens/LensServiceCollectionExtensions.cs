using Lens.Abstractions;
using Lens.Core.Exporters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lens.Core;

/// <summary>Builder returned by <see cref="LensServiceCollectionExtensions.AddLens"/> for adding exporters.</summary>
public interface ILensBuilder
{
    /// <summary>The service collection.</summary>
    IServiceCollection Services { get; }
}

internal sealed class LensBuilder(IServiceCollection services) : ILensBuilder
{
    public IServiceCollection Services { get; } = services;
}

/// <summary>Registers the shared Lens host.</summary>
public static class LensServiceCollectionExtensions
{
    /// <summary>
    /// Adds the shared Lens host: the <see cref="ILensRecorder"/>, the shared <see cref="IRedactionPipeline"/>,
    /// and the module registry used by the unified dashboard (<c>MapLens()</c> in HttpLens.Dashboard).
    /// Lens packages (<c>AddHttpLens()</c>, <c>AddJwtLens()</c>, …) register their modules into this host.
    /// Safe to call more than once; every <paramref name="configure"/> callback is applied.
    /// </summary>
    public static ILensBuilder AddLens(this IServiceCollection services, Action<LensOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<LensOptions>();
        if (configure is not null)
            services.Configure(configure);

        services.TryAddSingleton<IRedactionPipeline>(sp => new DefaultRedactionPipeline(
            sp.GetRequiredService<IOptions<LensOptions>>().Value.SensitiveKeys,
            sp.GetServices<IRedactor>()));
        services.TryAddSingleton<LensRecorder>();
        services.TryAddSingleton<ILensRecorder>(sp => sp.GetRequiredService<LensRecorder>());

        return new LensBuilder(services);
    }

    /// <summary>Adds a custom exporter.</summary>
    public static ILensBuilder AddExporter<TExporter>(this ILensBuilder builder)
        where TExporter : class, ILensExporter
    {
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILensExporter, TExporter>());
        return builder.EnsureExportService();
    }

    /// <summary>Adds an exporter instance.</summary>
    public static ILensBuilder AddExporter(this ILensBuilder builder, ILensExporter exporter)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        builder.Services.AddSingleton(exporter);
        return builder.EnsureExportService();
    }

    /// <summary>Writes one line per entry to standard output.</summary>
    public static ILensBuilder AddConsoleExporter(this ILensBuilder builder) =>
        builder.AddExporter(new ConsoleLensExporter());

    /// <summary>Appends entries to a <c>.lens</c> NDJSON file readable by the <c>dotnet lens</c> tool.</summary>
    public static ILensBuilder AddJsonFileExporter(this ILensBuilder builder, string path = "diagnostics.lens") =>
        builder.AddExporter(new JsonFileLensExporter(path));

    /// <summary>
    /// Emits entries as <see cref="System.Diagnostics.Activity"/> spans from the <c>Lens</c> ActivitySource
    /// and as <c>lens.entries</c> / <c>lens.entry.duration</c> metrics from the <c>Lens</c> Meter.
    /// Add <c>"Lens"</c> as a source/meter in your OpenTelemetry configuration.
    /// </summary>
    public static ILensBuilder AddOpenTelemetryExporter(this ILensBuilder builder) =>
        builder.AddExporter(new OpenTelemetryLensExporter());

    /// <summary>Sends entries to a Seq server using the CLEF raw ingestion endpoint.</summary>
    public static ILensBuilder AddSeqExporter(this ILensBuilder builder, string serverUrl, string? apiKey = null) =>
        builder.AddExporter(new SeqLensExporter(serverUrl, apiKey));

    private static ILensBuilder EnsureExportService(this ILensBuilder builder)
    {
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LensExportService>());
        return builder;
    }
}
