using System.Text;
using HttpLens.Core.Models;

namespace HttpLens.Core.Export;

/// <summary>
/// Exports <see cref="HttpTrafficRecord"/>s as a <c>.http</c> file understood by the Visual Studio,
/// Rider and VS Code REST Client editors. Values that HttpLens redacted stay redacted.
/// </summary>
public static class HttpFileExporter
{
    private static readonly HashSet<string> SkippedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Length",
        "Host",
        "Transfer-Encoding",
        "Connection",
    };

    /// <summary>Generates a <c>.http</c> request block that reproduces the captured request.</summary>
    public static string Export(HttpTrafficRecord record) => Export([record]);

    /// <summary>Generates a <c>.http</c> file with one request block per record, separated by <c>###</c>.</summary>
    public static string Export(IEnumerable<HttpTrafficRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var sb = new StringBuilder();
        var first = true;

        foreach (var record in records)
        {
            if (!first)
                sb.Append('\n');
            first = false;

            sb.Append("### ").Append(record.RequestMethod).Append(' ').Append(record.RequestUri);
            sb.Append(" (captured ").Append(record.Timestamp.ToString("O")).Append(")\n");
            if (ContainsVariableSyntax(record))
                sb.Append(VariableWarning);
            sb.Append(record.RequestMethod).Append(' ').Append(record.RequestUri).Append(" HTTP/1.1\n");

            foreach (var (name, values) in record.RequestHeaders)
            {
                if (SkippedHeaders.Contains(name))
                    continue;

                sb.Append(name).Append(": ").Append(string.Join(", ", values)).Append('\n');
            }

            if (!string.IsNullOrEmpty(record.RequestBody))
            {
                sb.Append('\n').Append(EscapeBody(record.RequestBody));
                if (!record.RequestBody.EndsWith('\n'))
                    sb.Append('\n');
            }
        }

        return sb.ToString();
    }

    // REST Client editors expand {{name}} as a variable and have no escape for it, so flag affected requests.
    internal const string VariableWarning =
        "# Note: this request contains \"{{\", which REST Client editors treat as a variable reference.\n";

    private static bool ContainsVariableSyntax(HttpTrafficRecord record)
    {
        if (record.RequestUri.Contains("{{", StringComparison.Ordinal) ||
            (record.RequestBody?.Contains("{{", StringComparison.Ordinal) ?? false))
            return true;

        foreach (var (_, values) in record.RequestHeaders)
        {
            foreach (var value in values)
            {
                if (value.Contains("{{", StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    // A line starting with "###" would start a new request block in .http files.
    private static string EscapeBody(string body) =>
        string.Join('\n', body.Replace("\r\n", "\n").Split('\n')
            .Select(line => line.StartsWith("###", StringComparison.Ordinal) ? " " + line : line));
}
