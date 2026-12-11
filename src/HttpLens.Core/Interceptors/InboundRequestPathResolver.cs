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
    private const string AccessorTypeName = "Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.Abstractions";

    private readonly object? _accessor;
    private readonly PropertyInfo? _httpContextProperty;

    public InboundRequestPathResolver(IServiceProvider services)
    {
        var accessorType = Type.GetType(AccessorTypeName, throwOnError: false);
        if (accessorType is null)
            return;

        _accessor = services.GetService(accessorType);
        _httpContextProperty = accessorType.GetProperty("HttpContext");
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
        if (_accessor is null || _httpContextProperty is null)
            return null;

        try
        {
            var httpContext = _httpContextProperty.GetValue(_accessor);
            var request = httpContext?.GetType().GetProperty("Request")?.GetValue(httpContext);
            if (request is null)
                return null;

            var requestType = request.GetType();
            var method = requestType.GetProperty("Method")?.GetValue(request) as string;
            var pathBase = requestType.GetProperty("PathBase")?.GetValue(request)?.ToString();
            var path = requestType.GetProperty("Path")?.GetValue(request)?.ToString();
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
