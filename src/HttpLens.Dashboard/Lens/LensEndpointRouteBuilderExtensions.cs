using System.Runtime.CompilerServices;
using HttpLens.Core.Configuration;
using HttpLens.Dashboard.Extensions;
using HttpLens.Dashboard.Middleware;
using Microsoft.AspNetCore.SignalR;
using Lens.Abstractions;
using Lens.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lens.Dashboard;

/// <summary>Maps the unified Lens dashboard.</summary>
public static class LensEndpointRouteBuilderExtensions
{
    /// <summary>Header used to send the Lens API key.</summary>
    public const string ApiKeyHeaderName = "X-Lens-Key";

    internal const string ShellResourceName = "Lens.Dashboard.index.html";
    private const string BasePathPlaceholder = "__LENS_BASE_PATH__";

    private static readonly ConditionalWeakTable<IServiceProvider, HashSet<string>> MappedPaths = new();

    /// <summary>
    /// Maps the unified Lens dashboard (default <c>/lens</c>, from <see cref="LensOptions.DashboardPath"/>):
    /// one tab per installed Lens module, plus the JSON API and <c>.lens</c> export.
    /// Also maps the HttpLens dashboard when HttpLens is installed and it has not been mapped yet.
    /// Maps nothing when the Lens host is disabled or the current environment is not allowed.
    /// </summary>
    public static IEndpointRouteBuilder MapLens(this IEndpointRouteBuilder endpoints, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var recorder = endpoints.ServiceProvider.GetService<ILensRecorder>();
        if (recorder is null || !recorder.IsActive)
            return endpoints;

        var options = endpoints.ServiceProvider.GetRequiredService<IOptionsMonitor<LensOptions>>().CurrentValue;
        path = NormalizePath(path ?? options.DashboardPath);
        if (!TryMarkMapped(endpoints, "lens:" + path))
            return endpoints;

        var api = endpoints.MapGroup($"{path}/api").ExcludeFromDescription();
        api.AddEndpointFilter(async (ctx, next) => ValidateSecurity(ctx.HttpContext, KeyTransport.Header) ?? await next(ctx));
        if (!string.IsNullOrEmpty(options.AuthorizationPolicy))
            api.RequireAuthorization(options.AuthorizationPolicy);

        api.MapGet("/modules", (HttpContext ctx) =>
        {
            var lens = ctx.RequestServices.GetRequiredService<ILensRecorder>();
            var modules = LensModuleRegistry.Discover(ctx.RequestServices).Select(m => new
            {
                m.Id,
                m.DisplayName,
                m.Icon,
                m.Order,
                m.Description,
                m.Version,
                m.PackageId,
                m.DashboardUrl,
                EntryCount = lens.Count(m.Id),
                Snapshot = SafeSnapshot(m.Source)
            });
            return Results.Json(modules, LensFile.JsonOptions);
        });

        api.MapGet("/modules/{id}/entries", (string id, int? skip, int? take, ILensRecorder lens) =>
            Results.Json(new
            {
                Total = lens.Count(id),
                Entries = lens.Query(id, Math.Max(0, skip ?? 0), Math.Clamp(take ?? 100, 1, 1000))
            }, LensFile.JsonOptions));

        api.MapDelete("/modules/{id}/entries", (string id, ILensRecorder lens) =>
        {
            lens.Clear(id);
            return Results.NoContent();
        });

        api.MapGet("/entries/{id:guid}", (Guid id, ILensRecorder lens) =>
            lens.GetById(id) is { } entry ? Results.Json(entry, LensFile.JsonOptions) : Results.NotFound());

        api.MapGet("/export", async (HttpContext ctx, string? module, ILensRecorder lens) =>
        {
            var entries = lens.Query(module, 0, int.MaxValue);
            ctx.Response.ContentType = "application/x-ndjson";
            ctx.Response.Headers.ContentDisposition =
                $"attachment; filename=\"{(string.IsNullOrEmpty(module) ? "lens" : module)}-{DateTime.UtcNow:yyyyMMddHHmmss}{LensFile.Extension}\"";
            await LensFile.WriteAsync(ctx.Response.Body, entries.Reverse(), ctx.RequestAborted);
        });

        async Task ServeShell(HttpContext context)
        {
            // The shell is static HTML with no data, so (like /_httplens) it is not gated by the API key.
            var failure = ValidateSecurity(context, KeyTransport.None);
            if (failure is not null)
            {
                await failure.ExecuteAsync(context);
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.WriteAsync(ShellHtml.Value.Replace(BasePathPlaceholder, path, StringComparison.Ordinal));
        }

        // Routing matches both "/lens" and "/lens/" with this single route.
        var shell = endpoints.Map(path, ServeShell).ExcludeFromDescription();
        if (!string.IsNullOrEmpty(options.AuthorizationPolicy))
            shell.RequireAuthorization(options.AuthorizationPolicy);

        // Make the HTTP tab work without a separate MapHttpLensDashboard() call. When mapped from here,
        // the HttpLens dashboard is also protected by the Lens gates (environment, API key, IPs, policy), and the
        // Lens API key or policy satisfies HttpLens's "authentication required outside Development" rule.
        // If the app already called MapHttpLensDashboard(), this is a no-op.
        var httpOptions = endpoints.ServiceProvider.GetService<IOptionsMonitor<HttpLensOptions>>()?.CurrentValue;
        if (httpOptions is not null && endpoints.ServiceProvider.GetServices<ILensModule>().Any(m => m.Id == "http"))
        {
            var httpGroup = endpoints.MapGroup(string.Empty);
            var lensPolicyProtected = !string.IsNullOrEmpty(options.AuthorizationPolicy);
            HttpLens.Dashboard.Extensions.EndpointRouteBuilderExtensions.MapHttpLensDashboardCore(
                httpGroup,
                httpOptions.DashboardPath,
                sp => lensPolicyProtected ||
                      !string.IsNullOrEmpty(sp.GetRequiredService<IOptionsMonitor<LensOptions>>().CurrentValue.ApiKey));
            var httpApiPrefix = "/" + httpOptions.DashboardPath.Trim().Trim('/') + "/api";
            ((IEndpointConventionBuilder)httpGroup).Finally(b => ApplyLensSecurity(b, httpApiPrefix));
            if (!string.IsNullOrEmpty(options.AuthorizationPolicy))
                httpGroup.RequireAuthorization(options.AuthorizationPolicy);
        }

        return endpoints;
    }

    /// <summary>Records that <paramref name="key"/> is mapped in this application; false when it already was.</summary>
    internal static bool TryMarkMapped(IEndpointRouteBuilder endpoints, string key)
    {
        var set = MappedPaths.GetValue(endpoints.ServiceProvider, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (set)
            return set.Add(key);
    }

    private static string NormalizePath(string path)
    {
        path = "/" + path.Trim().Trim('/');
        return path == "/" ? throw new ArgumentException("The Lens dashboard cannot be mapped at the root path.", nameof(path)) : path;
    }

    private static object? SafeSnapshot(ILensDiagnosticsContributor contributor)
    {
        try
        {
            return contributor.GetLatestSnapshot();
        }
        catch (Exception ex)
        {
            return new { error = ex.Message };
        }
    }

    private static void ApplyLensSecurity(EndpointBuilder endpointBuilder, string httpApiPrefix)
    {
        var inner = endpointBuilder.RequestDelegate;
        if (inner is null)
            return;

        // Hub: header or ?key= (browsers cannot set headers on WebSocket/SSE). API: header only. SPA shell: no key.
        var transport = endpointBuilder.Metadata.OfType<HubMetadata>().Any()
            ? KeyTransport.HeaderOrQuery
            : endpointBuilder is RouteEndpointBuilder route &&
              route.RoutePattern.RawText is { } raw &&
              ('/' + raw.TrimStart('/')).StartsWith(httpApiPrefix, StringComparison.OrdinalIgnoreCase)
                ? KeyTransport.Header
                : KeyTransport.None;

        endpointBuilder.RequestDelegate = async context =>
        {
            var failure = ValidateSecurity(context, transport);
            if (failure is not null)
            {
                await failure.ExecuteAsync(context);
                return;
            }

            await inner(context);
        };
    }

    private enum KeyTransport { None, Header, HeaderOrQuery }

    private static IResult? ValidateSecurity(HttpContext context, KeyTransport transport)
    {
        var lens = context.RequestServices.GetService<ILensRecorder>();
        if (lens is null || !lens.IsActive)
            return Results.NotFound();

        var opts = context.RequestServices.GetRequiredService<IOptionsMonitor<LensOptions>>().CurrentValue;

        var remoteIp = context.Connection.RemoteIpAddress;
        if (opts.AllowedIpRanges.Count > 0 &&
            (remoteIp is null || !IpAllowlistMiddleware.IsIpAllowed(remoteIp, opts.AllowedIpRanges)))
        {
            return Results.Json(new { error = "Access denied" }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrEmpty(opts.ApiKey) || transport == KeyTransport.None)
            return null;

        var provided = context.Request.Headers[ApiKeyHeaderName].FirstOrDefault()
            ?? context.Request.Headers[ApiKeyValidator.HeaderName].FirstOrDefault();
        if (provided is null && transport == KeyTransport.HeaderOrQuery)
            provided = context.Request.Query[ApiKeyValidator.QueryParamName].FirstOrDefault();

        return ApiKeyValidator.KeysMatch(provided, opts.ApiKey)
            ? null
            : Results.Json(new { error = "Invalid or missing Lens API key" }, statusCode: StatusCodes.Status401Unauthorized);
    }

    private static readonly Lazy<string> ShellHtml = new(() =>
    {
        using var stream = typeof(LensEndpointRouteBuilderExtensions).Assembly.GetManifestResourceStream(ShellResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ShellResourceName}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
}
