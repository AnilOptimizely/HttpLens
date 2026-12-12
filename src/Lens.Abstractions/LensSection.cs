namespace Lens.Abstractions;

/// <summary>
/// A titled table of diagnostics data inside a <see cref="LensDiagnosticsSnapshot"/>.
/// Dashboards render each section as a table with <see cref="Columns"/> as headers and one row per entry in <see cref="Rows"/>.
/// </summary>
public sealed class LensSection
{
    /// <summary>
    /// Initializes a new instance of <see cref="LensSection"/>.
    /// </summary>
    /// <param name="title">The section heading.</param>
    /// <param name="columns">The column headers.</param>
    /// <param name="rows">The table rows. Each row should have one cell per column. Values should already be redacted where appropriate.</param>
    public LensSection(string title, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Columns = columns ?? throw new ArgumentNullException(nameof(columns));
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
    }

    /// <summary>
    /// The section heading.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// The column headers.
    /// </summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>
    /// The table rows, each with one cell per column. Values should already be redacted where appropriate.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }
}
