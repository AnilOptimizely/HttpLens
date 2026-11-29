namespace Lens.Abstractions;

/// <summary>
/// A Lens that plugs into the shared host and gets its own tab in the unified <c>/lens</c> dashboard.
/// Register implementations with <c>services.TryAddEnumerable(ServiceDescriptor.Singleton&lt;ILensModule, T&gt;())</c>.
/// </summary>
/// <remarks>
/// Packages that only implement <see cref="ILensDiagnosticsContributor"/> are still shown in the dashboard,
/// with a generated id, a default icon, and their snapshot only.
/// </remarks>
public interface ILensModule : ILensDiagnosticsContributor
{
    /// <summary>URL-safe module id used for routes and <see cref="LensEntry.Module"/> (e.g. <c>"http"</c>).</summary>
    string Id { get; }

    /// <summary>Short icon for the dashboard navigation (an emoji or 1–2 characters).</summary>
    string Icon { get; }

    /// <summary>Sort order in the dashboard navigation (lower first).</summary>
    int Order { get; }

    /// <summary>
    /// Optional URL of a module-specific UI to embed in the tab.
    /// When <see langword="null"/>, the dashboard renders the module's entries generically.
    /// </summary>
    string? DashboardUrl { get; }
}
