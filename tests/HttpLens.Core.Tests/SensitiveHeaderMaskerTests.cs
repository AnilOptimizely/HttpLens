using HttpLens.Core.Interceptors;
using Xunit;

namespace HttpLens.Core.Tests;

public class SensitiveHeaderMaskerTests
{
    [Theory]
    [InlineData("Bearer fake-test-token-value-for-unit-testing")]
    [InlineData("abc")]
    [InlineData("12345678")]
    [InlineData("")]
    public void MasksSensitiveValuesEntirely_WithoutLeakingAnyCharacters(string value)
    {
        var headers = new Dictionary<string, string[]>
        {
            ["Authorization"] = [value]
        };
        var sensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Authorization" };

        var result = SensitiveHeaderMasker.Mask(headers, sensitive);

        Assert.Equal("[REDACTED]", result["Authorization"][0]);
    }

    [Fact]
    public void MasksEveryValueOfAMultiValueHeader()
    {
        var headers = new Dictionary<string, string[]>
        {
            ["Set-Cookie"] = ["session=abc123", "csrf=def456"]
        };
        var sensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Set-Cookie" };

        var result = SensitiveHeaderMasker.Mask(headers, sensitive);

        Assert.Equal(new[] { "[REDACTED]", "[REDACTED]" }, result["Set-Cookie"]);
    }

    [Fact]
    public void LeavesNonSensitiveHeadersUntouched()
    {
        var headers = new Dictionary<string, string[]>
        {
            ["Content-Type"] = ["application/json"],
            ["Authorization"] = ["Bearer mytoken123"]
        };
        var sensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Authorization" };

        var result = SensitiveHeaderMasker.Mask(headers, sensitive);

        Assert.Equal("application/json", result["Content-Type"][0]);
        Assert.Equal("[REDACTED]", result["Authorization"][0]);
    }

    [Fact]
    public void CaseInsensitiveMatching()
    {
        var headers = new Dictionary<string, string[]>
        {
            ["authorization"] = ["Bearer longtoken1234"]
        };
        var sensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Authorization" };

        var result = SensitiveHeaderMasker.Mask(headers, sensitive);

        Assert.Equal("[REDACTED]", result["authorization"][0]);
    }
}
