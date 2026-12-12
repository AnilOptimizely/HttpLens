using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using HttpLens.Core.Configuration;
using Lens.Abstractions;

namespace HttpLens.Core.Redaction;

/// <summary>
/// Redacts sensitive values from captured bodies and request URIs using <see cref="IRedactor"/>.
/// </summary>
public static partial class TrafficRedactor
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ConditionalWeakTable<HashSet<string>, IRedactor> Redactors = new();

    /// <summary>Gets a redactor for <see cref="HttpLensOptions.SensitiveBodyKeys"/>.</summary>
    public static IRedactor ForBody(HttpLensOptions options) => ForKeys(options.SensitiveBodyKeys);

    /// <summary>Gets a redactor for <see cref="HttpLensOptions.SensitiveQueryKeys"/>.</summary>
    public static IRedactor ForQuery(HttpLensOptions options) => ForKeys(options.SensitiveQueryKeys);

    // The redactor reads the live key set, so one instance per set can be reused across requests.
    private static IRedactor ForKeys(HashSet<string> keys) =>
        Redactors.GetValue(keys, static k => new KeySetRedactor(k));

    /// <summary>
    /// Redacts sensitive properties in a JSON or <c>application/x-www-form-urlencoded</c> body.
    /// Other content types are returned unchanged.
    /// </summary>
    /// <param name="body">The captured body text (may be truncated).</param>
    /// <param name="contentType">The body's Content-Type header value, if known.</param>
    /// <param name="redactor">Redactor that decides which keys are sensitive.</param>
    public static string RedactBody(string body, string? contentType, IRedactor redactor)
    {
        if (string.IsNullOrEmpty(body))
            return body;

        var mediaType = contentType?.Split(';', 2)[0].Trim();

        if (IsFormUrlEncoded(mediaType))
            return RedactPairs(body, redactor);

        if (IsJson(mediaType) || (string.IsNullOrEmpty(mediaType) && LooksLikeJson(body)))
            return RedactJson(body, redactor);

        return body;
    }

    /// <summary>
    /// Redacts credentials in the user-info part (<c>user:password@</c>) and sensitive query-string
    /// parameter values in <paramref name="uri"/>.
    /// </summary>
    public static string RedactUri(string uri, IRedactor redactor)
    {
        if (string.IsNullOrEmpty(uri))
            return uri;

        uri = RedactUserInfo(uri);

        var queryStart = uri.IndexOf('?');
        if (queryStart < 0)
            return uri;

        var fragmentStart = uri.IndexOf('#', queryStart);
        var queryEnd = fragmentStart < 0 ? uri.Length : fragmentStart;
        var query = uri[(queryStart + 1)..queryEnd];
        var redacted = RedactPairs(query, redactor);

        return ReferenceEquals(redacted, query)
            ? uri
            : string.Concat(uri.AsSpan(0, queryStart + 1), redacted, uri.AsSpan(queryEnd));
    }

    private static string RedactUserInfo(string uri)
    {
        var schemeEnd = uri.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
            return uri;

        var authorityStart = schemeEnd + 3;
        var authorityEnd = uri.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0)
            authorityEnd = uri.Length;

        if (authorityEnd == authorityStart)
            return uri;

        var at = uri.LastIndexOf('@', authorityEnd - 1, authorityEnd - authorityStart);
        return at < 0
            ? uri
            : string.Concat(uri.AsSpan(0, authorityStart), DefaultRedactor.RedactedPlaceholder, uri.AsSpan(at));
    }

    private static bool IsFormUrlEncoded(string? mediaType) =>
        string.Equals(mediaType, "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);

    private static bool IsJson(string? mediaType) =>
        mediaType is not null &&
        (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
         mediaType.Equals("text/json", StringComparison.OrdinalIgnoreCase) ||
         mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static bool LooksLikeJson(string body)
    {
        var trimmed = body.AsSpan().TrimStart();
        return trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[');
    }

    private static string RedactPairs(string pairs, IRedactor redactor)
    {
        if (pairs.Length == 0)
            return pairs;

        var parts = pairs.Split('&');
        var changed = false;

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;

            var rawKey = part[..eq];
            string key;
            try
            {
                key = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                key = rawKey;
            }

            if (redactor.IsSensitive(key))
            {
                parts[i] = rawKey + "=" + redactor.Redact(part[(eq + 1)..]);
                changed = true;
            }
        }

        return changed ? string.Join('&', parts) : pairs;
    }

    private static string RedactJson(string body, IRedactor redactor)
    {
        // Splice redactions into the original text so the stored body keeps its wire formatting.
        var bytes = Encoding.UTF8.GetBytes(body);
        List<(int Start, int End)>? spans = null;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || !redactor.IsSensitive(reader.GetString()!))
                    continue;

                if (!reader.Read() || reader.TokenType == JsonTokenType.Null)
                    continue;

                var start = (int)reader.TokenStartIndex;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    reader.Skip();

                (spans ??= []).Add((start, (int)reader.BytesConsumed));
            }
        }
        catch (JsonException)
        {
            // Truncated or otherwise invalid JSON — fall back to a best-effort scan.
            return RedactJsonFallback(body, redactor);
        }

        if (spans is null)
            return body;

        var builder = new StringBuilder(body.Length);
        var position = 0;
        foreach (var (start, end) in spans)
        {
            builder.Append(Encoding.UTF8.GetString(bytes, position, start - position));
            var original = Encoding.UTF8.GetString(bytes, start, end - start);
            builder.Append(JsonSerializer.Serialize(redactor.Redact(original), CompactJson));
            position = end;
        }

        builder.Append(Encoding.UTF8.GetString(bytes, position, bytes.Length - position));
        return builder.ToString();
    }

    private static string RedactJsonFallback(string body, IRedactor redactor) =>
        JsonPropertyRegex().Replace(body, match =>
        {
            if (!redactor.IsSensitive(match.Groups["key"].Value))
                return match.Value;

            return $"{match.Groups["prefix"].Value}\"{redactor.Redact(match.Groups["value"].Value)}\"";
        });

    // "key" : "string value" (possibly unterminated when truncated) | number | true | false | null
    [GeneratedRegex("""(?<prefix>"(?<key>(?:[^"\\]|\\.)*)"\s*:\s*)(?<value>"(?:[^"\\]|\\.)*"?|-?[\w.+\-]+)""")]
    private static partial Regex JsonPropertyRegex();

    /// <summary>
    /// <see cref="IRedactor"/> over a live options key set, so runtime option changes are honoured.
    /// </summary>
    private sealed class KeySetRedactor(HashSet<string> keys) : IRedactor
    {
        public string Redact(string? value) => value is null ? string.Empty : DefaultRedactor.RedactedPlaceholder;

        public bool IsSensitive(string key)
        {
            if (keys.Contains(key))
                return true;

            if (ReferenceEquals(keys.Comparer, StringComparer.OrdinalIgnoreCase))
                return false;

            foreach (var k in keys)
            {
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
