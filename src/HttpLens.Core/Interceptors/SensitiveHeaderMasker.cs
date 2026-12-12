using Lens.Abstractions;

namespace HttpLens.Core.Interceptors;

/// <summary>Replaces values of sensitive headers with <c>[REDACTED]</c> before storing traffic records.</summary>
public static class SensitiveHeaderMasker
{
    /// <summary>
    /// Returns a new dictionary where values of sensitive headers are masked.
    /// </summary>
    /// <param name="headers">The original headers dictionary.</param>
    /// <param name="sensitiveHeaderNames">Case-insensitive set of header names to mask.</param>
    public static Dictionary<string, string[]> Mask(
        Dictionary<string, string[]> headers,
        HashSet<string> sensitiveHeaderNames)
    {
        var result = new Dictionary<string, string[]>(headers.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, values) in headers)
        {
            if (sensitiveHeaderNames.Contains(name))
            {
                result[name] = Redacted(values.Length);
            }
            else
            {
                result[name] = values;
            }
        }

        return result;
    }

    private static string[] Redacted(int count)
    {
        var masked = new string[count];
        Array.Fill(masked, DefaultRedactor.RedactedPlaceholder);
        return masked;
    }
}
