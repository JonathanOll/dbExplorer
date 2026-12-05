using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Tests;

public sealed class AwsEndpointTests
{
    [Theory]
    [InlineData("http://dynamodb.us-east-1.localhost.localstack.cloud:4566")]
    [InlineData("http://localhost.localstack.cloud:4566")]
    [InlineData("http://DynamoDB.US-EAST-1.LocalHost.LocalStack.Cloud:4566")]
    [InlineData("http://127.0.0.1:4566")]
    [InlineData("http://[::1]:4566")]
    public void LoopbackHosts_NoPlainHttpWarning(string url) =>
        Assert.Null(AwsEndpoint.Check(url).Warning);

    [Theory]
    [InlineData("http://evil-localhost.localstack.cloud.example.com:4566")]
    [InlineData("http://localhost.localstack.cloud.evil.com")]
    [InlineData("http://xlocalhost.localstack.cloud")]
    [InlineData("http://localstack.cloud")]
    public void LookAlikes_StillWarn(string url) =>
        Assert.Equal(AwsEndpoint.PlainHttpWarning, AwsEndpoint.Check(url).Warning);

    [Fact]
    public void Localhost_IsRewrittenTo127_WithNote()
    {
        var check = AwsEndpoint.Check("http://localhost:4566");
        Assert.Equal("http://127.0.0.1:4566", check.Url);
        Assert.Equal(AwsEndpoint.LocalhostNote, check.Note);
    }
}
