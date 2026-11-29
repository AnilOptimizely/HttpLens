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

    /// <summary>Headers whose values will be masked in captured traffic. Not implemented in v0.1.</summary>
    public HashSet<string> SensitiveHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Cookie",
        "Set-Cookie",
        "X-Api-Key"
    };

    /// <summary>
    /// When <see langword="true"/>, sensitive header values are replaced entirely with <c>[REDACTED]</c>
    /// (the Lens family standard) instead of the legacy partial mask that keeps the first and last 4 characters.
    /// Default: <see langword="false"/> in 1.x for backward compatibility.
    /// Data in the shared Lens recorder and exporters is always fully redacted.
    /// </summary>
    public bool FullyRedactSensitiveHeaders { get; set; }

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
    /// Environments where HttpLens is allowed to run.
    /// If non-empty, HttpLens will only activate when the current hosting environment
    /// matches one of these values (case-insensitive).
    /// When empty (default), HttpLens runs in all environments.
    /// Example: ["Development", "Staging"]
    /// </summary>
    public List<string> AllowedEnvironments { get; set; } = [];

    /// <summary>   
    /// API key required to access the dashboard and API endpoints.
    /// When null or empty, no API key authentication is required (development mode).
    /// The key can be provided via the X-HttpLens-Key request header or ?key= query parameter.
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
