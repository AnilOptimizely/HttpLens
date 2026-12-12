using HttpLens.Core.Configuration;
using HttpLens.Core.Redaction;
using Xunit;

namespace HttpLens.Core.Tests;

public class TrafficRedactorTests
{
    private static readonly HttpLensOptions Options = new();
    private const string FakeValue = "placeholder-not-a-credential";

    [Fact]
    public void TokenEndpointJsonResponse_RedactsTokensButKeepsOtherFields()
    {
        const string body = """{"access_token":"eyJhbGciOi.secret.sig","token_type":"Bearer","expires_in":3600,"refresh_token":"r-123","id_token":"id-456"}""";

        var redacted = TrafficRedactor.RedactBody(body, "application/json; charset=utf-8", TrafficRedactor.ForBody(Options));

        Assert.Contains("\"access_token\":\"[REDACTED]\"", redacted);
        Assert.Contains("\"refresh_token\":\"[REDACTED]\"", redacted);
        Assert.Contains("\"id_token\":\"[REDACTED]\"", redacted);
        Assert.Contains("\"token_type\":\"Bearer\"", redacted);
        Assert.Contains("\"expires_in\":3600", redacted);
        Assert.DoesNotContain("secret", redacted);
    }

    [Fact]
    public void NestedJsonObjectsAndArrays_AreRedactedRecursively_CaseInsensitive()
    {
        const string body = $$$"""{"user":{"name":"a","Password":"{{{FakeValue}}}"},"clients":[{"client_secret":"s1"},{"client_secret":{"nested":"s2"}}]}""";

        var redacted = TrafficRedactor.RedactBody(body, "application/vnd.api+json", TrafficRedactor.ForBody(Options));

        Assert.Contains("\"name\":\"a\"", redacted);
        Assert.DoesNotContain(FakeValue, redacted);
        Assert.DoesNotContain("s1", redacted);
        Assert.DoesNotContain("s2", redacted);
    }

    [Fact]
    public void TruncatedJson_FallsBackToPatternRedaction()
    {
        const string body = """{"access_token":"abc123","data":[1,2,3""";

        var redacted = TrafficRedactor.RedactBody(body, "application/json", TrafficRedactor.ForBody(Options));

        Assert.DoesNotContain("abc123", redacted);
        Assert.Contains("[REDACTED]", redacted);
    }

    [Fact]
    public void FormUrlEncodedBody_RedactsSensitiveFields()
    {
        const string body = "grant_type=password&username=alice&password=" + FakeValue + "&client_secret=xyz";

        var redacted = TrafficRedactor.RedactBody(body, "application/x-www-form-urlencoded", TrafficRedactor.ForBody(Options));

        Assert.Contains("grant_type=password", redacted);
        Assert.Contains("username=alice", redacted);
        Assert.DoesNotContain(FakeValue, redacted);
        Assert.DoesNotContain("xyz", redacted);
    }

    [Fact]
    public void BodyWithoutSensitiveKeys_IsReturnedUnchanged()
    {
        const string body = "{ \"id\": 1,\n  \"name\": \"widget\" }";

        Assert.Same(body, TrafficRedactor.RedactBody(body, "application/json", TrafficRedactor.ForBody(Options)));
    }

    [Fact]
    public void NonJsonNonFormBody_IsReturnedUnchanged()
    {
        const string body = "access_token=abc";

        Assert.Equal(body, TrafficRedactor.RedactBody(body, "text/plain", TrafficRedactor.ForBody(Options)));
    }

    [Fact]
    public void CustomSensitiveBodyKey_IsHonoured()
    {
        var options = new HttpLensOptions();
        options.SensitiveBodyKeys.Add("ssn");

        var redacted = TrafficRedactor.RedactBody("""{"ssn":"123-45-6789"}""", "application/json", TrafficRedactor.ForBody(options));

        Assert.DoesNotContain("6789", redacted);
    }

    [Theory]
    [InlineData("https://api.example.com/cb?code=abc&state=xyz", "code=[REDACTED]", "state=xyz")]
    [InlineData("https://api.example.com/v1?api_key=k1&page=2", "api_key=[REDACTED]", "page=2")]
    [InlineData("https://api.example.com/v1?ACCESS_TOKEN=t&x=1#frag", "ACCESS_TOKEN=[REDACTED]", "#frag")]
    public void SensitiveQueryValues_AreRedacted(string uri, string expectedRedacted, string expectedKept)
    {
        var redacted = TrafficRedactor.RedactUri(uri, TrafficRedactor.ForQuery(Options));

        Assert.Contains(expectedRedacted, redacted);
        Assert.Contains(expectedKept, redacted);
    }

    [Fact]
    public void UriWithoutSensitiveQuery_IsUnchanged()
    {
        const string uri = "https://api.example.com/v1/items?page=2&size=10";

        Assert.Equal(uri, TrafficRedactor.RedactUri(uri, TrafficRedactor.ForQuery(Options)));
    }

    [Theory]
    [InlineData("https://user:" + FakeValue + "@api.example.com/x", "https://[REDACTED]@api.example.com/x")]
    [InlineData("https://token@api.example.com", "https://[REDACTED]@api.example.com")]
    [InlineData("https://api.example.com/path@v2?q=a@b", "https://api.example.com/path@v2?q=a@b")]
    public void UriUserInfo_IsRedacted(string uri, string expected)
    {
        Assert.Equal(expected, TrafficRedactor.RedactUri(uri, TrafficRedactor.ForQuery(Options)));
    }

    [Fact]
    public void JsonRedaction_PreservesOriginalFormatting()
    {
        const string body = "{\n  \"access_token\" : \"abc\",\n  \"nested\": { \"password\": [1, 2] },\n  \"keep\": \"é\"\n}";

        var redacted = TrafficRedactor.RedactBody(body, "application/json", TrafficRedactor.ForBody(Options));

        Assert.Equal("{\n  \"access_token\" : \"[REDACTED]\",\n  \"nested\": { \"password\": \"[REDACTED]\" },\n  \"keep\": \"é\"\n}", redacted);
    }

    [Fact]
    public void Redactors_AreReusedPerKeySet()
    {
        Assert.Same(TrafficRedactor.ForBody(Options), TrafficRedactor.ForBody(Options));
    }
}
