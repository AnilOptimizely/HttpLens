using Lens.Abstractions;
using Lens.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Lens.Dashboard;

/// <summary>Describes one tab in the unified Lens dashboard.</summary>
internal sealed record LensModuleDescriptor(
    string Id,
    string DisplayName,
    string Icon,
    int Order,
    string? Description,
    string? Version,
    string PackageId,
    string? DashboardUrl,
    ILensDiagnosticsContributor Source);

/// <summary>
/// Discovers dashboard tabs from DI: every <see cref="ILensModule"/>, plus any plain
/// <see cref="ILensDiagnosticsContributor"/> (e.g. JwtLens 0.2.x) so older Lenses still get a tab.
/// </summary>
internal static class LensModuleRegistry
{
    public static IReadOnlyList<LensModuleDescriptor> Discover(IServiceProvider services)
    {
        var result = new List<LensModuleDescriptor>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenInstances = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var module in services.GetServices<ILensModule>())
        {
            if (!seenInstances.Add(module) || !seenIds.Add(module.Id))
                continue;
            result.Add(new LensModuleDescriptor(
                module.Id, module.Metadata.DisplayName, module.Icon, module.Order,
                module.Metadata.Description, module.Metadata.Version, module.Metadata.PackageId,
                module.DashboardUrl, module));
        }

        var fallbackOrder = 1000;
        foreach (var contributor in services.GetServices<ILensDiagnosticsContributor>())
        {
            if (contributor is ILensModule || !seenInstances.Add(contributor))
                continue;
            var id = DeriveId(contributor.Metadata.PackageId);
            if (!seenIds.Add(id))
                continue;
            result.Add(new LensModuleDescriptor(
                id, contributor.Metadata.DisplayName, "🔍", fallbackOrder++,
                contributor.Metadata.Description, contributor.Metadata.Version, contributor.Metadata.PackageId,
                null, contributor));
        }

        return [.. result.OrderBy(m => m.Order).ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary><c>JwtLens</c> → <c>jwt</c>, <c>Acme.GcLens</c> → <c>acme.gc</c>.</summary>
    internal static string DeriveId(string packageId)
    {
        var id = packageId.Trim().ToLowerInvariant();
        if (id.EndsWith("lens", StringComparison.Ordinal) && id.Length > 4)
            id = id[..^4].TrimEnd('.', '-', '_');
        return id;
    }
}
