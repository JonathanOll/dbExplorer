using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Tests;

public class AwsArnTests
{
    [Theory]
    [InlineData("arn:aws:iam::123456789012:role/reader", "aws", "123456789012", "reader")]
    [InlineData("arn:aws-cn:iam::123456789012:role/team/sub/reader", "aws-cn", "123456789012", "team/sub/reader")]
    [InlineData("  arn:aws-us-gov:iam::000000000001:role/a_b-c.d@e  ", "aws-us-gov", "000000000001", "a_b-c.d@e")]
    public void TryParseRole_Valid(string text, string partition, string account, string path)
    {
        Assert.True(AwsArn.TryParseRole(text, out var arn));
        Assert.Equal(new AwsArn(partition, account, path), arn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("reader")]
    [InlineData("arn:aws:iam::12345678901:role/reader")]
    [InlineData("arn:aws:iam::1234567890123:role/reader")]
    [InlineData("arn:aws:sts::123456789012:role/reader")]
    [InlineData("arn:aws:iam::123456789012:user/reader")]
    [InlineData("arn:aws:iam::123456789012:role/")]
    [InlineData("arn:aws:iam::123456789012:role/a//b")]
    [InlineData("arn:aws:iam::123456789012:role/a b")]
    [InlineData("arn:aws-xx:iam::123456789012:role/reader")]
    [InlineData("arn:aws:iam::123456789012:role/reader\nx")]
    public void TryParseRole_Invalid(string? text) => Assert.False(AwsArn.TryParseRole(text, out _));

    [Fact]
    public void InvalidMessage_QuotesTheText() =>
        Assert.Equal("The role ARN \"x\" is not valid: expected arn:aws:iam::123456789012:role/name.", AwsArn.InvalidMessage(" x "));
}
