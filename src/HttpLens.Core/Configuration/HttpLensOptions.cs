namespace HttpLens.Core.Configuration;

/// <summary>Options for configuring the HttpLens middleware.</summary>
public sealed class HttpLensOptions
{
    /// <summary>Maximum number of traffic records to keep in memory. Default: 500.</summary>
    public int MaxStoredRecords { get; set; } = 500;

    /// <summary>Maximum number of characters to capture per request/response body. Default: 64000.</summary>
    public int MaxBodyCaptureSize { get; set; } = 64_000;

    /// <summary>URL path where the dashboard UI is served. Default: "/_httplens".</summary>
    public string DashboardPath { get; set; } = "/_httplens";

    /// <summary>
    /// Headers whose values are replaced with <c>[REDACTED]</c> before traffic is stored.
    /// Matching is case-insensitive.
    /// </summary>
    public HashSet<string> SensitiveHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Proxy-Authorization",
        "Cookie",
        "Set-Cookie",
        "X-Api-Key"
    };

    /// <summary>
    /// No effect since 2.0: sensitive header values are always replaced with <c>[REDACTED]</c>.
    /// Retained so code written against 1.4 still compiles.
    /// </summary>
    [Obsolete("Sensitive headers are always fully redacted since HttpLens 2.0. This property has no effect and will be removed in a future major version.")]
    public bool FullyRedactSensitiveHeaders { get; set; }

    /// <summary>
    /// Property names whose values are replaced with <c>[REDACTED]</c> in captured JSON and
    /// <c>application/x-www-form-urlencoded</c> request/response bodies. Matching is case-insensitive.
    /// </summary>
    public HashSet<string> SensitiveBodyKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "access_token",
        "refresh_token",
        "id_token",
        "client_secret",
        "client_assertion",
        "password",
        "secret",
        "api_key",
        "apikey"
    };

    /// <summary>
    /// Query-string parameter names whose values are replaced with <c>[REDACTED]</c> in captured
    /// request URIs. Matching is case-insensitive.
    /// </summary>
    public HashSet<string> SensitiveQueryKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "access_token",
        "refresh_token",
        "id_token",
        "token",
        "code",
        "client_secret",
        "password",
        "api_key",
        "apikey",
        "key",
        "sig",
        "signature"
    };

    /// <summary>Whether to capture request bodies. Default: true.</summary>
    public bool CaptureRequestBody { get; set; } = true;

    /// <summary>Whether to capture response bodies. Default: true.</summary>
    public bool CaptureResponseBody { get; set; } = true;

    /// <summary>Whether to capture traffic from manually-created HttpClient instances via DiagnosticListener. Default: true.</summary>
    public bool EnableDiagnosticInterception { get; set; } = true;

    /// <summary>
    /// Master switch to enable/disable all HttpLens functionality.
    /// When false, the delegating handler becomes a pass-through (no capture),
    /// and the dashboard/API endpoints return 404.
    /// Default: true.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Environments where HttpLens is allowed to run (case-insensitive).
    /// When empty (default), <see cref="Lens.Abstractions.EnvironmentGuard.DefaultAllowedEnvironments"/>
    /// is used, i.e. HttpLens only runs in <c>Development</c>.
    /// Outside the allowed environments no handler is attached and the dashboard is not mapped.
    /// Example: ["Development", "Staging"]
    /// </summary>
    public List<string> AllowedEnvironments { get; set; } = [];

    /// <summary>
    /// Explicit escape hatch that lets HttpLens run in every environment, ignoring
    /// <see cref="AllowedEnvironments"/>. Default: <see langword="false"/>.
    /// Outside <c>Development</c> the dashboard still requires <see cref="ApiKey"/> or
    /// <see cref="AuthorizationPolicy"/>.
    /// </summary>
    public bool AllowAllEnvironments { get; set; }

    /// <summary>
    /// API key required to access the dashboard API and SignalR hub.
    /// When null or empty, no API key authentication is required.
    /// REST API calls must send the key in the <c>X-HttpLens-Key</c> header. The SignalR hub also
    /// accepts <c>?key=</c> because browsers cannot set headers on WebSocket connections.
    /// The dashboard page itself contains no traffic data and does not require the key; open it as
    /// <c>/_httplens?key=...</c> and the UI stores the key and removes it from the address bar.
    /// Outside <c>Development</c>, either this or <see cref="AuthorizationPolicy"/> must be set.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Name of an ASP.NET Core authorization policy to apply to all dashboard and API endpoints.
    /// The policy must be registered via AddAuthorization() in the host application.
    /// When null (default), no authorization policy is applied.
    /// Example: "HttpLensAccess"
    /// </summary>
    public string? AuthorizationPolicy { get; set; }

    /// <summary>
    /// IP addresses or CIDR ranges allowed to access the dashboard and API.
    /// When empty (default), all IP addresses are allowed.
    /// Supports IPv4, IPv6, and CIDR notation.
    /// Example: ["10.0.0.0/8", "192.168.1.0/24", "::1", "127.0.0.1"]
    /// </summary>
    public List<string> AllowedIpRanges { get; set; } = [];

    /// <summary>
    /// Glob-style patterns for URLs that should NOT be captured.
    /// If a request URL matches ANY pattern in this list, it is excluded from capture.
    /// Exclude patterns take precedence over <see cref="IncludeUrlPatterns"/>.
    /// Supports <c>*</c> wildcard (matches any sequence of characters).
    /// When empty (default), no URLs are excluded.
    /// Example: ["*health*", "https://internal-service/*", "*/api/ping"]
    /// </summary>
    public List<string> ExcludeUrlPatterns { get; set; } = [];

    /// <summary>
    /// Glob-style patterns for URLs that should be captured.
    /// When non-empty, ONLY URLs matching at least one pattern in this list are captured.
    /// <see cref="ExcludeUrlPatterns"/> takes precedence — a URL matching both lists is excluded.
    /// Supports <c>*</c> wildcard (matches any sequence of characters).
    /// When empty (default), all URLs are captured (subject to exclude patterns).
    /// Example: ["https://api.github.com/*", "*/graphql"]
    /// </summary>
    public List<string> IncludeUrlPatterns { get; set; } = [];

    /// <summary>
    /// Enables SQLite-backed persistence for captured traffic.
    /// When <see langword="false"/> (default), in-memory storage is used.
    /// </summary>
    public bool EnableSqlitePersistence { get; set; }

    /// <summary>
    /// SQLite database file path used when <see cref="EnableSqlitePersistence"/> is enabled.
    /// Default: <c>httplens.db</c>.
    /// </summary>
    public string SqliteDatabasePath { get; set; } = "httplens.db";
}
