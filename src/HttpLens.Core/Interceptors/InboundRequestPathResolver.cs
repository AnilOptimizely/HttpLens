using System.Diagnostics;
using System.Reflection;

namespace HttpLens.Core.Interceptors;

/// <summary>
/// Resolves the inbound ASP.NET Core request that triggered an outbound call, so traffic records can be
/// correlated with the request that caused them. HttpLens.Core does not reference ASP.NET Core, so the
/// lookup uses the hosting <see cref="Activity"/> and, when registered, <c>IHttpContextAccessor</c> via reflection.
/// </summary>
internal sealed class InboundRequestPathResolver
{
    private const string HostingActivityName = "Microsoft.AspNetCore.Hosting.HttpRequestIn";
    private const string AbstractionsAssembly = ", Microsoft.AspNetCore.Http.Abstractions";
    private const string AccessorTypeName = "Microsoft.AspNetCore.Http.IHttpContextAccessor" + AbstractionsAssembly;
    private const string HttpContextTypeName = "Microsoft.AspNetCore.Http.HttpContext" + AbstractionsAssembly;
    private const string HttpRequestTypeName = "Microsoft.AspNetCore.Http.HttpRequest" + AbstractionsAssembly;

    private readonly object? _accessor;
    private readonly PropertyInfo? _httpContextProperty;
    private readonly PropertyInfo? _requestProperty;
    private readonly PropertyInfo? _methodProperty;
    private readonly PropertyInfo? _pathBaseProperty;
    private readonly PropertyInfo? _pathProperty;

    public InboundRequestPathResolver(IServiceProvider services)
    {
        var accessorType = Type.GetType(AccessorTypeName, throwOnError: false);
        if (accessorType is null)
            return;

        // Only used when the application registered IHttpContextAccessor itself; HttpLens never registers it.
        _accessor = services.GetService(accessorType);
        if (_accessor is null)
            return;

        // Resolve the abstract members once; reflection per captured call is avoided.
        var requestType = Type.GetType(HttpRequestTypeName, throwOnError: false);
        _httpContextProperty = accessorType.GetProperty("HttpContext");
        _requestProperty = Type.GetType(HttpContextTypeName, throwOnError: false)?.GetProperty("Request");
        _methodProperty = requestType?.GetProperty("Method");
        _pathBaseProperty = requestType?.GetProperty("PathBase");
        _pathProperty = requestType?.GetProperty("Path");
    }

    /// <summary>Returns the inbound request path (or route template), or <see langword="null"/> outside a request.</summary>
    public string? Resolve() => FromActivity(Activity.Current) ?? FromHttpContext();

    internal static string? FromActivity(Activity? activity)
    {
        for (var current = activity; current is not null; current = current.Parent)
        {
            if (current.OperationName != HostingActivityName)
                continue;

            var route = current.GetTagItem("http.route") as string;
            var path = current.GetTagItem("url.path") as string;
            if (string.IsNullOrEmpty(route) && string.IsNullOrEmpty(path))
                return null;

            var method = current.GetTagItem("http.request.method") as string;
            var target = string.IsNullOrEmpty(route) ? path : route;
            return string.IsNullOrEmpty(method) ? target : $"{method} {target}";
        }

        return null;
    }

    private string? FromHttpContext()
    {
        if (_accessor is null || _httpContextProperty is null || _requestProperty is null)
            return null;

        try
        {
            var httpContext = _httpContextProperty.GetValue(_accessor);
            var request = httpContext is null ? null : _requestProperty.GetValue(httpContext);
            if (request is null)
                return null;

            var method = _methodProperty?.GetValue(request) as string;
            var pathBase = _pathBaseProperty?.GetValue(request)?.ToString();
            var path = _pathProperty?.GetValue(request)?.ToString();
            var fullPath = string.Concat(pathBase, path);
            if (string.IsNullOrEmpty(fullPath))
                return null;

            return string.IsNullOrEmpty(method) ? fullPath : $"{method} {fullPath}";
        }
        catch
        {
            // The request may have completed (disposed context); correlation is best-effort.
            return null;
        }
    }
}
