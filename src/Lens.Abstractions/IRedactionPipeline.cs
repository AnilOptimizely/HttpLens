namespace Lens.Abstractions;

/// <summary>
/// Shared redaction rules applied by every Lens before data is stored, displayed, or exported.
/// </summary>
public interface IRedactionPipeline
{
    /// <summary>The placeholder that replaces sensitive values.</summary>
    string Placeholder { get; }

    /// <summary>Whether values for <paramref name="key"/> (header, claim, query parameter, JSON property…) are sensitive.</summary>
    bool IsSensitive(string key);

    /// <summary>Returns <see cref="Placeholder"/> when <paramref name="key"/> is sensitive; otherwise <paramref name="value"/>.</summary>
    string? Redact(string key, string? value);

    /// <summary>Redacts sensitive query-string parameter values in a URL.</summary>
    string RedactUrl(string url);

    /// <summary>
    /// Redacts sensitive property values in a JSON or form-urlencoded body.
    /// Returns the input unchanged when it is neither.
    /// </summary>
    string? RedactBody(string? body);
}
