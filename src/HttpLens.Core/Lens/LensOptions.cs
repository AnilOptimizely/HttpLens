using Lens.Abstractions;

namespace Lens.Core;

/// <summary>Options for the shared Lens host registered by <see cref="LensServiceCollectionExtensions.AddLens"/>.</summary>
public sealed class LensOptions
{
    /// <summary>Master switch. When <see langword="false"/>, nothing is recorded and the dashboard returns 404. Default: <see langword="true"/>.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>URL path of the unified dashboard. Default: <c>/lens</c>.</summary>
    public string DashboardPath { get; set; } = "/lens";

    /// <summary>
    /// Hosting environments where the Lens host is active (case-insensitive). Default: <c>["Development"]</c>.
    /// Use <c>["*"]</c> to allow every environment. Outside these environments nothing is recorded and no dashboard is mapped.
    /// </summary>
    public List<string> Environments { get; set; } = [.. EnvironmentGuard.DefaultAllowedEnvironments];

    /// <summary>Storage used by the shared recorder. Default: <c>LensStorage.InMemory(maxEntries: 1000)</c>.</summary>
    public LensStorage Storage { get; set; } = LensStorage.InMemory();

    /// <summary>
    /// Keys (headers, claims, query parameters, JSON properties) whose values are always redacted.
    /// Default: <see cref="DefaultRedactionPipeline.DefaultSensitiveKeys"/>.
    /// </summary>
    public HashSet<string> SensitiveKeys { get; set; } = new(DefaultRedactionPipeline.DefaultSensitiveKeys, StringComparer.OrdinalIgnoreCase);

    /// <summary>API key required for the dashboard (header <c>X-Lens-Key</c> or <c>?key=</c>). Default: none.</summary>
    public string? ApiKey { get; set; }

    /// <summary>ASP.NET Core authorization policy applied to the dashboard. Default: none.</summary>
    public string? AuthorizationPolicy { get; set; }

    /// <summary>IP addresses or CIDR ranges allowed to access the dashboard. Default: all.</summary>
    public List<string> AllowedIpRanges { get; set; } = [];

    /// <summary>Capacity of the background export queue. Entries are dropped (and counted) when full. Default: 10000.</summary>
    public int ExportQueueCapacity { get; set; } = 10_000;
}
