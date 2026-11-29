using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lens.Abstractions;

/// <summary>
/// Default <see cref="IRedactionPipeline"/>. A key is sensitive when it matches a configured key
/// (case-insensitive, ignoring <c>-</c> and <c>_</c>) or when any registered <see cref="IRedactor"/> reports it as sensitive.
/// </summary>
public sealed class DefaultRedactionPipeline : IRedactionPipeline
{
    /// <summary>Keys redacted by default across all Lenses.</summary>
    public static IReadOnlyList<string> DefaultSensitiveKeys { get; } =
    [
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie",
        "X-Api-Key", "Api-Key", "ApiKey", "X-HttpLens-Key", "X-Lens-Key", "Ocp-Apim-Subscription-Key",
        "password", "passwd", "pwd", "secret", "client_secret",
        "token", "access_token", "refresh_token", "id_token", "private_key"
    ];

    private readonly HashSet<string> _keys;
    private readonly IRedactor[] _redactors;

    /// <summary>Creates a pipeline.</summary>
    /// <param name="sensitiveKeys">Sensitive keys; defaults to <see cref="DefaultSensitiveKeys"/> when <see langword="null"/>.</param>
    /// <param name="redactors">Additional redactors consulted by <see cref="IsSensitive"/>.</param>
    public DefaultRedactionPipeline(IEnumerable<string>? sensitiveKeys = null, IEnumerable<IRedactor>? redactors = null)
    {
        _keys = new HashSet<string>((sensitiveKeys ?? DefaultSensitiveKeys).Select(Normalize), StringComparer.OrdinalIgnoreCase);
        _redactors = redactors?.ToArray() ?? [];
    }

    /// <inheritdoc />
    public string Placeholder => DefaultRedactor.RedactedPlaceholder;

    /// <inheritdoc />
    public bool IsSensitive(string key)
    {
        if (string.IsNullOrEmpty(key))
            return false;

        if (_keys.Contains(Normalize(key)))
            return true;

        foreach (var redactor in _redactors)
        {
            if (redactor.IsSensitive(key))
                return true;
        }

        return false;
    }

    /// <inheritdoc />
    public string? Redact(string key, string? value) =>
        value is not null && IsSensitive(key) ? Placeholder : value;

    /// <inheritdoc />
    public string RedactUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return url;

        var queryStart = url.IndexOf('?');
        if (queryStart < 0)
            return url;

        var fragmentStart = url.IndexOf('#', queryStart);
        var query = fragmentStart < 0 ? url[(queryStart + 1)..] : url[(queryStart + 1)..fragmentStart];
        var fragment = fragmentStart < 0 ? string.Empty : url[fragmentStart..];

        return url[..(queryStart + 1)] + RedactFormEncoded(query) + fragment;
    }

    /// <inheritdoc />
    public string? RedactBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return body;

        // Captured bodies may end with a truncation marker; redact the content before it.
        var markerIndex = body.IndexOf(TruncationMarker, StringComparison.Ordinal);
        if (markerIndex >= 0)
            return RedactBody(body[..markerIndex]) + body[markerIndex..];

        var trimmed = body.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            return RedactJson(body);

        // Heuristic for application/x-www-form-urlencoded bodies.
        if (body.Contains('=') && !body.Contains(' ') && !body.Contains('\n'))
            return RedactFormEncoded(body);

        return body;
    }

    private const string TruncationMarker = "\n--- TRUNCATED";

    // "key": "string" or "key": scalar — used when a body is not valid JSON (e.g. truncated).
    private static readonly Regex JsonPropertyPattern = new(
        """
        "((?:[^"\\]|\\.)*)"(\s*:\s*)("(?:[^"\\]|\\.)*"?|[-\w.+]+)
        """,
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private string RedactFormEncoded(string query)
    {
        var parts = query.Split('&');
        var builder = new StringBuilder(query.Length);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
                builder.Append('&');

            var part = parts[i];
            var eq = part.IndexOf('=');
            if (eq > 0 && IsSensitive(Uri.UnescapeDataString(part[..eq].Replace('+', ' '))))
                builder.Append(part, 0, eq + 1).Append(Placeholder);
            else
                builder.Append(part);
        }

        return builder.ToString();
    }

    private string RedactJson(string json)
    {
        try
        {
            var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
            return root is not null && RedactNode(root) ? root.ToJsonString() : json;
        }
        catch (Exception)
        {
            // Invalid, truncated, or duplicate-key JSON: fail closed with a token-level scan.
            return RedactJsonFallback(json);
        }
    }

    private string RedactJsonFallback(string json)
    {
        try
        {
            return JsonPropertyPattern.Replace(json, match =>
                IsSensitive(match.Groups[1].Value)
                    ? $"\"{match.Groups[1].Value}\"{match.Groups[2].Value}\"{Placeholder}\""
                    : match.Value);
        }
        catch (RegexMatchTimeoutException)
        {
            return Placeholder;
        }
    }

    private bool RedactNode(JsonNode node)
    {
        var changed = false;
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj.ToList())
                {
                    if (IsSensitive(name) && child is not null)
                    {
                        obj[name] = Placeholder;
                        changed = true;
                    }
                    else if (child is not null)
                    {
                        changed |= RedactNode(child);
                    }
                }
                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null)
                        changed |= RedactNode(child);
                }
                break;
        }

        return changed;
    }

    private static string Normalize(string key) => key.Replace("-", string.Empty).Replace("_", string.Empty);
}
