using Lens.Abstractions;
using Xunit;

namespace Lens.Abstractions.Tests;

public class DefaultRedactionPipelineTests
{
    private readonly DefaultRedactionPipeline _pipeline = new();

    [Theory]
    [InlineData("Authorization")]
    [InlineData("set-cookie")]
    [InlineData("client_secret")]
    [InlineData("Client-Secret")]
    [InlineData("ACCESS_TOKEN")]
    public void IsSensitive_MatchesNormalisedKeys(string key) => Assert.True(_pipeline.IsSensitive(key));

    [Fact]
    public void IsSensitive_ConsultsCustomRedactors()
    {
        var pipeline = new DefaultRedactionPipeline(redactors: [new CustomRedactor()]);
        Assert.True(pipeline.IsSensitive("x-internal"));
        Assert.False(pipeline.IsSensitive("accept"));
    }

    [Fact]
    public void RedactUrl_RedactsSensitiveQueryValuesOnly()
    {
        var url = _pipeline.RedactUrl("https://api.test/x?token=abc&page=2#frag");
        Assert.Equal("https://api.test/x?token=[REDACTED]&page=2#frag", url);
    }

    [Fact]
    public void RedactBody_RedactsNestedJsonProperties()
    {
        var body = _pipeline.RedactBody("""{"user":"bob","auth":{"password":"p"},"items":[{"api_key":"k"}]}""");
        Assert.DoesNotContain("\"p\"", body);
        Assert.DoesNotContain("\"k\"", body);
        Assert.Contains("bob", body);
    }

    [Fact]
    public void RedactBody_RedactsFormEncodedAndLeavesOtherTextUntouched()
    {
        Assert.Equal("grant_type=password&password=[REDACTED]", _pipeline.RedactBody("grant_type=password&password=hunter2"));
        Assert.Equal("plain text", _pipeline.RedactBody("plain text"));
        Assert.Null(_pipeline.RedactBody(null));
    }

    [Fact]
    public void RedactBody_DuplicateJsonKeys_DoesNotThrowAndRedacts()
    {
        var body = _pipeline.RedactBody("""{"a":1,"a":2,"password":"p"}""");
        Assert.DoesNotContain("\"p\"", body);
    }

    [Fact]
    public void RedactBody_TruncatedBodies_FailClosed()
    {
        const string marker = "\n--- TRUNCATED (99999 chars total) ---";

        var json = _pipeline.RedactBody("""{"user":"bob","password":"hunter2","nested":{"client_secret":"abc""" + marker);
        Assert.DoesNotContain("hunter2", json);
        Assert.DoesNotContain("abc", json);
        Assert.Contains("bob", json);
        Assert.EndsWith(marker, json);

        var form = _pipeline.RedactBody("user=bob&password=hunter2" + marker);
        Assert.Equal("user=bob&password=[REDACTED]" + marker, form);
    }

    private sealed class CustomRedactor : IRedactor
    {
        public bool IsSensitive(string key) => key == "x-internal";
        public string Redact(string? value) => "[REDACTED]";
    }
}
