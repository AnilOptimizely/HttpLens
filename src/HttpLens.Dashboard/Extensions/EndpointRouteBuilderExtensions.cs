using HttpLens.Core.Configuration;
using HttpLens.Dashboard.Api;
using HttpLens.Dashboard.Hubs;
using HttpLens.Dashboard.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HttpLens.Dashboard.Extensions;

/// <summary>Extension methods for mounting the HttpLens dashboard onto a route builder.</summary>
public static class EndpointRouteBuilderExtensions
{
    /// <summary>
    /// Mounts the HttpLens dashboard SPA, its JSON API and SignalR hub at <paramref name="path"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing is mapped (so every dashboard route returns 404) unless the hosting environment is allowed by
    /// <see cref="HttpLensOptions.AllowedEnvironments"/> (Development when empty) or
    /// <see cref="HttpLensOptions.AllowAllEnvironments"/> is set.
    /// </para>
    /// <para>
    /// Outside Development, <see cref="HttpLensOptions.ApiKey"/> or <see cref="HttpLensOptions.AuthorizationPolicy"/>
    /// must be configured (when mapped by <c>MapLens()</c>, the Lens <c>ApiKey</c> or <c>AuthorizationPolicy</c>
    /// also counts); otherwise an <see cref="InvalidOperationException"/> is thrown at startup. The rule is
    /// re-checked on every API and hub request, so a configuration reload that removes the API key makes those
    /// endpoints return 404 instead of opening them.
    /// </para>
    /// <para>
    /// The enabled switch, IP allowlist and API key are enforced on the JSON API and hub. The SPA shell
    /// (static HTML/JS, no traffic data) is gated by the enabled switch, IP allowlist and authorization policy only.
    /// </para>
    /// </remarks>
    /// <param name="endpoints">The application's endpoint route builder.</param>
    /// <param name="path">The base URL path. Defaults to <see cref="HttpLensOptions.DashboardPath"/>.</param>
    public static IEndpointRouteBuilder MapHttpLensDashboard(
        this IEndpointRouteBuilder endpoints,
        string? path = null)
        => MapHttpLensDashboardCore(endpoints, path, externallyProtected: null);

    /// <summary>
    /// Maps the dashboard. <paramref name="externallyProtected"/>, when set, reports whether an outer gate
    /// (for example the Lens host's API key or policy) authenticates requests; it is evaluated at startup and
    /// on every API/hub request and counts as protection for the "auth required outside Development" rule.
    /// </summary>
    internal static IEndpointRouteBuilder MapHttpLensDashboardCore(
        IEndpointRouteBuilder endpoints,
        string? path,
        Func<IServiceProvider, bool>? externallyProtected)
    {
        var optionsMonitor = endpoints.ServiceProvider.GetRequiredService<IOptionsMonitor<HttpLensOptions>>();
        var options = optionsMonitor.CurrentValue;
        var environment = endpoints.ServiceProvider.GetService<IHostEnvironment>();

        if (!HttpLensEnvironment.IsAllowed(options, environment))
            return endpoints;

        if (environment?.IsDevelopment() != true &&
            string.IsNullOrEmpty(options.ApiKey) &&
            string.IsNullOrEmpty(options.AuthorizationPolicy) &&
            externallyProtected?.Invoke(endpoints.ServiceProvider) != true)
        {
            throw new InvalidOperationException(
                $"HttpLens dashboard is enabled in the '{environment?.EnvironmentName ?? "(unknown)"}' environment " +
                $"without authentication. Set {nameof(HttpLensOptions)}.{nameof(HttpLensOptions.ApiKey)} or " +
                $"{nameof(HttpLensOptions)}.{nameof(HttpLensOptions.AuthorizationPolicy)}, or restrict " +
                $"{nameof(HttpLensOptions.AllowedEnvironments)} to Development.");
        }

        path = string.IsNullOrWhiteSpace(path) ? options.DashboardPath : path;
        path = "/" + path.Trim().Trim('/');

        // MapLens() maps this dashboard automatically; avoid duplicate routes if both are called.
        if (!Lens.Dashboard.LensEndpointRouteBuilderExtensions.TryMarkMapped(endpoints, "http:" + path))
            return endpoints;

        var authorizationPolicy = options.AuthorizationPolicy;
        var policyProtected = !string.IsNullOrEmpty(authorizationPolicy);

        // JSON API: header-only API key.
        var apiGroup = endpoints.MapHttpLensApi(path, authorizationPolicy);
        apiGroup.AddEndpointFilter(async (ctx, next) =>
        {
            var securityFailure = ValidateSecurity(ctx.HttpContext, allowQueryKey: false, policyProtected, externallyProtected);
            if (securityFailure is not null)
                return securityFailure;

            return await next(ctx);
        });

        // SignalR endpoint for real-time updates (when SignalR services are available).
        // Browsers cannot send custom headers on WebSocket/SSE, so the hub also accepts ?key=.
        if (endpoints.ServiceProvider.GetService<Microsoft.AspNetCore.SignalR.HubLifetimeManager<TrafficHub>>() is not null)
        {
            var hubEndpoint = endpoints.MapHub<TrafficHub>($"{path}/hub").ExcludeFromDescription();
            ApplySecurityGate(hubEndpoint, allowQueryKey: true, policyProtected, externallyProtected);
            if (!string.IsNullOrEmpty(authorizationPolicy))
                hubEndpoint.RequireAuthorization(authorizationPolicy);
        }

        // SPA shell pipeline: EnabledGuard → IpAllowlist → handler.
        RequestDelegate BuildShellHandler(RequestDelegate handler)
        {
            var appBuilder = endpoints.CreateApplicationBuilder();
            appBuilder.UseMiddleware<EnabledGuardMiddleware>(path);
            appBuilder.UseMiddleware<IpAllowlistMiddleware>(path);
            appBuilder.Run(handler);
            return appBuilder.Build();
        }

        // Shared handler that serves static assets or falls back to index.html.
        async Task ServeStaticOrIndex(HttpContext context)
        {
            var slug = (string?)context.Request.RouteValues["slug"] ?? string.Empty;

            // Empty slug means /_httplens or /_httplens/ — serve index.html.
            if (string.IsNullOrEmpty(slug))
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                await DashboardMiddleware.TryServeResourceAsync(DashboardMiddleware.IndexHtmlResourceName, context);
                return;
            }

            var resourceName = BuildResourceName(slug);

            if (!await DashboardMiddleware.TryServeResourceAsync(resourceName, context))
            {
                // SPA fallback — serve index.html for unknown paths.
                context.Response.ContentType = "text/html; charset=utf-8";
                await DashboardMiddleware.TryServeResourceAsync(DashboardMiddleware.IndexHtmlResourceName, context);
            }
        }

        var shellPipeline = BuildShellHandler(ServeStaticOrIndex);

        // Map both /_httplens/{**slug} (catches /_httplens/ and all sub-paths)
        var catchAll = endpoints.Map($"{path}/{{**slug}}", shellPipeline).ExcludeFromDescription();

        // Map /_httplens exactly (no trailing slash) using the same handler — no redirect.
        var baseRoute = endpoints.Map(path, shellPipeline).ExcludeFromDescription();

        // Apply ASP.NET Core authorization policy to SPA routes when configured.
        if (!string.IsNullOrEmpty(authorizationPolicy))
        {
            catchAll.RequireAuthorization(authorizationPolicy);
            baseRoute.RequireAuthorization(authorizationPolicy);
        }

        return endpoints;
    }

    private static IResult? ValidateSecurity(
        HttpContext context, bool allowQueryKey, bool policyProtected, Func<IServiceProvider, bool>? externallyProtected)
    {
        var monitor = context.RequestServices.GetRequiredService<IOptionsMonitor<HttpLensOptions>>();
        var opts = monitor.CurrentValue;

        if (!opts.IsEnabled)
            return Results.NotFound();

        // Re-check the startup rule on every request: a configuration reload that removes the API key must not
        // leave the API and hub open outside Development. The policy is fixed when the endpoints are mapped.
        if (!policyProtected &&
            string.IsNullOrEmpty(opts.ApiKey) &&
            externallyProtected?.Invoke(context.RequestServices) != true &&
            context.RequestServices.GetService<IHostEnvironment>()?.IsDevelopment() != true)
        {
            return Results.NotFound();
        }

        var remoteIp = context.Connection.RemoteIpAddress;
        if (opts.AllowedIpRanges.Count > 0 &&
            (remoteIp is null || !IpAllowlistMiddleware.IsIpAllowed(remoteIp, opts.AllowedIpRanges)))
        {
            return Results.Json(
                new { error = "Access denied" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return ApiKeyValidator.IsAuthorized(context, opts.ApiKey, allowQueryKey)
            ? null
            : Results.Json(
                new { error = "Invalid or missing HttpLens API key" },
                statusCode: StatusCodes.Status401Unauthorized);
    }

    private static void ApplySecurityGate(
        IEndpointConventionBuilder builder, bool allowQueryKey, bool policyProtected, Func<IServiceProvider, bool>? externallyProtected)
    {
        builder.Add(endpointBuilder =>
        {
            var original = endpointBuilder.RequestDelegate;
            if (original is null)
                return;

            endpointBuilder.RequestDelegate = async context =>
            {
                var securityFailure = ValidateSecurity(context, allowQueryKey, policyProtected, externallyProtected);
                if (securityFailure is not null)
                {
                    await securityFailure.ExecuteAsync(context);
                    return;
                }

                await original(context);
            };
        });
    }

    private static string BuildResourceName(string slug)
    {
        // Convert URL path segments to embedded resource name convention.
        // e.g. "js/httplens.bundle.js" → "HttpLens.Dashboard.wwwroot.js.httplens.bundle.js"
        var normalized = slug.Replace('/', '.').TrimStart('.');
        return $"HttpLens.Dashboard.wwwroot.{normalized}";
    }
}
