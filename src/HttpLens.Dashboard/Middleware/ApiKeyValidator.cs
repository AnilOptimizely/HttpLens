using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace HttpLens.Dashboard.Middleware;

/// <summary>
/// Validates the HttpLens API key. REST endpoints accept the key only via the <c>X-HttpLens-Key</c> header;
/// the SignalR hub additionally accepts <c>?key=</c> because browsers cannot set headers on WebSocket and
/// Server-Sent Events connections.
/// </summary>
internal static class ApiKeyValidator
{
    /// <summary>Name of the request header used to supply the API key.</summary>
    internal const string HeaderName = "X-HttpLens-Key";

    /// <summary>Name of the query parameter used to supply the API key to the SignalR hub.</summary>
    internal const string QueryParamName = "key";

    /// <summary>
    /// Returns <see langword="true"/> when no key is configured, or when the request supplies the configured key.
    /// </summary>
    /// <param name="context">The current request.</param>
    /// <param name="configuredKey">The configured API key.</param>
    /// <param name="allowQueryString">Whether <c>?key=</c> is accepted (SignalR hub only).</param>
    public static bool IsAuthorized(HttpContext context, string? configuredKey, bool allowQueryString)
    {
        if (string.IsNullOrEmpty(configuredKey))
            return true;

        string? provided = context.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrEmpty(provided) && allowQueryString)
            provided = context.Request.Query[QueryParamName].FirstOrDefault();

        return KeysMatch(provided, configuredKey);
    }

    /// <summary>Compares two keys in constant time with respect to their content and length.</summary>
    internal static bool KeysMatch(string? provided, string expected)
    {
        if (provided is null)
            return false;

        // Hashing first makes the comparison length-independent; FixedTimeEquals avoids early exit.
        Span<byte> providedHash = stackalloc byte[SHA256.HashSizeInBytes];
        Span<byte> expectedHash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(provided), providedHash);
        SHA256.HashData(Encoding.UTF8.GetBytes(expected), expectedHash);

        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}
