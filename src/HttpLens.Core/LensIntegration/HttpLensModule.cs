using System.Globalization;
using System.Reflection;
using HttpLens.Core.Configuration;
using HttpLens.Core.Storage;
using Lens.Abstractions;
using Microsoft.Extensions.Options;

namespace HttpLens.Core.LensIntegration;

/// <summary>The HTTP module of the shared Lens host. Its tab embeds the existing HttpLens dashboard.</summary>
internal sealed class HttpLensModule(ITrafficStore store, IOptionsMonitor<HttpLensOptions> options) : ILensModule
{
    internal const string ModuleId = "http";

    private static readonly string? PackageVersion = typeof(HttpLensModule).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];

    public string Id => ModuleId;

    public string Icon => "📡";

    public int Order => 10;

    public string? DashboardUrl => options.CurrentValue.DashboardPath;

    public LensPackageMetadata Metadata { get; } = new("HttpLens", "HTTP")
    {
        Description = "Outbound HttpClient traffic.",
        Version = PackageVersion
    };

    public LensDiagnosticsSnapshot? GetLatestSnapshot()
    {
        var records = store.GetAll();
        if (records.Count == 0)
            return null;

        return new LensDiagnosticsSnapshot(Metadata.PackageId)
        {
            EventCount = records.Count,
            Data = new Dictionary<string, string>
            {
                ["StoredRequests"] = records.Count.ToString(CultureInfo.InvariantCulture),
                ["FailedRequests"] = records.Count(r => !r.IsSuccess).ToString(CultureInfo.InvariantCulture),
                ["AverageDurationMs"] = records.Average(r => r.Duration.TotalMilliseconds).ToString("0", CultureInfo.InvariantCulture),
                ["RetriedRequests"] = records.Count(r => r.AttemptNumber > 1).ToString(CultureInfo.InvariantCulture)
            }
        };
    }
}
