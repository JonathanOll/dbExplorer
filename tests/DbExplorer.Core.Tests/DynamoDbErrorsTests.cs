using System.Net.Sockets;
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using DbExplorer.Core.Documents.DynamoDb;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

public class DynamoDbErrorsTests
{
    private static readonly AwsConfig Region = new("eu-west-3", AwsAuthKind.AccessKeys);
    private static readonly AwsConfig Sso = new("eu-west-3", AwsAuthKind.Profile, "dev-sso");
    private static readonly AwsConfig Local = new("", AwsAuthKind.Local, null, "http://localhost:1");

    public static TheoryData<Exception, AwsConfig, ConnectionStage, string> Cases()
    {
        var data = new TheoryData<Exception, AwsConfig, ConnectionStage, string>();
        foreach (var code in new[]
                 {
                     "UnrecognizedClientException", "InvalidSignatureException", "ExpiredTokenException", "IncompleteSignature",
                     "MissingAuthenticationToken", "InvalidClientTokenId",
                 })
        {
            data.Add(new AmazonDynamoDBException("m") { ErrorCode = code }, Region, ConnectionStage.AwsCredentials,
                $"AWS credentials: AWS refused the credentials ({code}): check the access keys or sign in again.");
        }

        data.Add(new AmazonDynamoDBException("m") { ErrorCode = "AccessDeniedException" }, Region, ConnectionStage.AwsPermission,
            "AWS permission: These credentials lack the permission dynamodb:ListTables.");
        data.Add(new AmazonClientException("No valid SSO Token could be found."), Sso, ConnectionStage.AwsCredentials,
            "AWS credentials: Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry.");
        // No profile name known: the hint names none rather than guessing "default".
        data.Add(new AmazonClientException("No valid SSO Token could be found."), Region, ConnectionStage.AwsCredentials,
            "AWS credentials: Your AWS sign-in has expired. Run \"aws sso login\" in a terminal, then retry.");
        data.Add(new HttpRequestException("refused"), Region, ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: refused");
        data.Add(new HttpRequestException("refused", new SocketException(10061)), Local, ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at http://127.0.0.1:1: " + new SocketException(10061).Message);
        data.Add(new AmazonServiceException("wrapped", new HttpRequestException("refused")), Region, ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: refused");
        data.Add(new TaskCanceledException("timed out", new TimeoutException("15 s")), Region, ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: 15 s");
        data.Add(new AmazonClientException("No RegionEndpoint or ServiceURL configured"), Region, ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: No RegionEndpoint or ServiceURL configured");
        data.Add(new InvalidOperationException("Assembly AWSSDK.SecurityToken could not be found or loaded."),
            new AwsConfig("", AwsAuthKind.Profile, "r"), ConnectionStage.AwsCredentials,
            "AWS credentials: The AWS profile \"r\" assumes a role (role_arn), which dbExplorer does not support yet.");
        data.Add(new InvalidOperationException("Assembly AWSSDK.Signin could not be found or loaded."),
            new AwsConfig("", AwsAuthKind.Profile, "web"), ConnectionStage.AwsCredentials,
            "AWS credentials: The AWS profile \"web\" uses console sign-in (aws login), which dbExplorer does not support yet.");
        data.Add(new AmazonDynamoDBException("Throttled") { ErrorCode = "ThrottlingException" }, Region, ConnectionStage.Database,
            "Database connection failed: Throttled");
        data.Add(new InvalidDataException("boom"), Region, ConnectionStage.Database, "Database connection failed: boom");
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Errors_Classify(Exception error, AwsConfig aws, ConnectionStage stage, string message)
    {
        var ex = DynamoDbErrors.Classify(error, aws);

        Assert.Equal(stage, ex.Stage);
        Assert.Equal(message, ex.Message);
        Assert.Same(error, ex.InnerException);
    }

    [Fact]
    public void SsoSignInExpired_NamesTheProfile()
    {
        Assert.Equal(
            "Your AWS sign-in has expired. Run \"aws sso login --profile p\" in a terminal, then retry.",
            DynamoDbErrors.SsoSignInExpired("p"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void SsoSignInExpired_WithoutAProfile_NamesNone(string? profile)
    {
        Assert.Equal(
            "Your AWS sign-in has expired. Run \"aws sso login\" in a terminal, then retry.",
            DynamoDbErrors.SsoSignInExpired(profile));
    }

    [Fact]
    public async Task ListAllAsync_FollowsTheCursor_AndTreatsNullPagesAsEmpty()
    {
        var pages = new Queue<(IReadOnlyList<string>?, string?)>(
        [
            (["a"], "a"),
            (null, "a2"),
            (["b"], null),
        ]);
        var cursors = new List<string?>();

        var names = await DynamoDbClient.ListAllAsync((cursor, _) =>
        {
            cursors.Add(cursor);
            return Task.FromResult(pages.Dequeue());
        }, CancellationToken.None);

        Assert.Equal(["a", "b"], names);
        Assert.Equal([null, "a", "a2"], cursors);
    }

    [Fact]
    public async Task ListAllAsync_Cancelled_Stops()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DynamoDbClient.ListAllAsync((_, _) =>
        {
            calls++;
            cts.Cancel();
            return Task.FromResult<(IReadOnlyList<string>?, string?)>((["x"], "x"));
        }, cts.Token));

        Assert.Equal(1, calls);
    }
}
