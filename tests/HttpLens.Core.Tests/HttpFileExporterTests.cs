using HttpLens.Core.Export;
using HttpLens.Core.Models;
using Xunit;

namespace HttpLens.Core.Tests;

public class HttpFileExporterTests
{
    [Fact]
    public void Export_ProducesRequestLineHeadersAndBody()
    {
        var record = new HttpTrafficRecord
        {
            Timestamp = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero),
            RequestMethod = "POST",
            RequestUri = "https://api.example.com/orders?api_key=[REDACTED]",
            RequestHeaders = new()
            {
                ["Content-Type"] = ["application/json"],
                ["Authorization"] = ["[REDACTED]"],
                ["Content-Length"] = ["12"],
                ["Host"] = ["api.example.com"],
            },
            RequestBody = "{\"id\":1}",
        };

        var http = HttpFileExporter.Export(record);

        Assert.StartsWith("### POST https://api.example.com/orders?api_key=[REDACTED] (captured 2025-01-02T03:04:05.0000000+00:00)\n", http);
        Assert.Contains("\nPOST https://api.example.com/orders?api_key=[REDACTED] HTTP/1.1\n", http);
        Assert.Contains("\nContent-Type: application/json\n", http);
        Assert.Contains("\nAuthorization: [REDACTED]\n", http);
        Assert.DoesNotContain("Content-Length", http);
        Assert.DoesNotContain("Host:", http);
        Assert.EndsWith("\n\n{\"id\":1}\n", http);
    }

    [Fact]
    public void Export_MultipleRecords_SeparatesBlocks()
    {
        var records = new[]
        {
            new HttpTrafficRecord { RequestMethod = "GET", RequestUri = "https://a.example/1" },
            new HttpTrafficRecord { RequestMethod = "DELETE", RequestUri = "https://a.example/2" },
        };

        var http = HttpFileExporter.Export(records);

        Assert.Equal(2, http.Split("### ").Length - 1);
        Assert.Contains("\nGET https://a.example/1 HTTP/1.1\n", http);
        Assert.Contains("\nDELETE https://a.example/2 HTTP/1.1\n", http);
    }

    [Fact]
    public void Export_BodyLineStartingWithSeparator_IsEscaped()
    {
        var record = new HttpTrafficRecord
        {
            RequestMethod = "POST",
            RequestUri = "https://a.example/md",
            RequestBody = "### heading\r\ntext",
        };

        var http = HttpFileExporter.Export(record);

        Assert.Contains("\n ### heading\ntext\n", http);
        Assert.DoesNotContain("\n###", http);
    }

    [Fact]
    public void Export_VariableSyntax_IsFlagged()
    {
        var withBraces = new HttpTrafficRecord { RequestMethod = "POST", RequestUri = "https://a.example/t", RequestBody = "Hello {{name}}" };
        var plain = new HttpTrafficRecord { RequestMethod = "GET", RequestUri = "https://a.example/t" };

        Assert.Contains(HttpFileExporter.VariableWarning, HttpFileExporter.Export(withBraces));
        Assert.DoesNotContain(HttpFileExporter.VariableWarning, HttpFileExporter.Export(plain));
    }
}
