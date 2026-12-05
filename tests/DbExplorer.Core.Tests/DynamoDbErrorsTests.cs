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

    public static TheoryData<Exception, AwsConfig, string, ConnectionStage, string> Cases()
    {
        var data = new TheoryData<Exception, AwsConfig, string, ConnectionStage, string>();
        foreach (var code in new[]
                 {
                     "UnrecognizedClientException", "InvalidSignatureException", "ExpiredTokenException", "IncompleteSignature",
                     "MissingAuthenticationToken", "InvalidClientTokenId",
                 })
        {
            data.Add(new AmazonDynamoDBException("m") { ErrorCode = code }, Region, "ListTables", ConnectionStage.AwsCredentials,
                $"AWS credentials: AWS refused the credentials ({code}): check the access keys or sign in again.");
        }

        data.Add(new AmazonDynamoDBException("m") { ErrorCode = "AccessDeniedException" }, Region, "ListTables", ConnectionStage.AwsPermission,
            "AWS permission: These credentials lack the permission dynamodb:ListTables.");
        data.Add(new AmazonClientException("No valid SSO Token could be found."), Sso, "ListTables", ConnectionStage.AwsCredentials,
            "AWS credentials: Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry.");
        // No profile name known: the hint names none rather than guessing "default".
        data.Add(new AmazonClientException("No valid SSO Token could be found."), Region, "ListTables", ConnectionStage.AwsCredentials,
            "AWS credentials: Your AWS sign-in has expired. Run \"aws sso login\" in a terminal, then retry.");
        data.Add(new HttpRequestException("refused"), Region, "ListTables", ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: refused");
        data.Add(new HttpRequestException("refused", new SocketException(10061)), Local, "ListTables", ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at http://127.0.0.1:1: " + new SocketException(10061).Message);
        data.Add(new AmazonServiceException("wrapped", new HttpRequestException("refused")), Region, "ListTables", ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: refused");
        data.Add(new TaskCanceledException("timed out", new TimeoutException("15 s")), Region, "ListTables", ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: 15 s");
        data.Add(new AmazonClientException("No RegionEndpoint or ServiceURL configured"), Region, "ListTables", ConnectionStage.AwsEndpoint,
            "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: No RegionEndpoint or ServiceURL configured");
        var role = new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, RoleArn: "arn:aws:iam::123456789012:role/reader");
        data.Add(new AmazonServiceException("User is not authorized to perform: sts:AssumeRole") { ErrorCode = "AccessDenied" }, role, "ListTables",
            ConnectionStage.AwsCredentials,
            "AWS credentials: The role \"arn:aws:iam::123456789012:role/reader\" could not be assumed: User is not authorized to perform: sts:AssumeRole."
            + " Check the role's trust policy and that these credentials may call sts:AssumeRole.");
        foreach (var code in new[] { "ExpiredToken", "RegionDisabledException", "InvalidClientTokenId" })
        {
            data.Add(new AmazonServiceException("m") { ErrorCode = code }, role, "ListTables", ConnectionStage.AwsCredentials,
                $"AWS credentials: AWS refused the credentials ({code}): check the access keys or sign in again.");
        }

        data.Add(new InvalidOperationException("Assembly AWSSDK.Signin could not be found or loaded."),
            new AwsConfig("", AwsAuthKind.Profile, "web"), "ListTables", ConnectionStage.AwsCredentials,
            "AWS credentials: The AWS profile \"web\" uses console sign-in (aws login), which dbExplorer does not support yet.");
        data.Add(new AmazonDynamoDBException("m") { ErrorCode = "AccessDeniedException" }, Region, "Scan", ConnectionStage.AwsPermission,
            "AWS permission: These credentials lack the permission dynamodb:Scan.");
        data.Add(new AmazonDynamoDBException("m") { ErrorCode = "AccessDeniedException" }, Region, "DescribeTable", ConnectionStage.AwsPermission,
            "AWS permission: These credentials lack the permission dynamodb:DescribeTable.");
        data.Add(new AmazonDynamoDBException("Requested resource not found") { ErrorCode = "ResourceNotFoundException" }, Region, "DescribeTable",
            ConnectionStage.AwsRequest, "DynamoDB request: The table was not found: Requested resource not found");
        data.Add(new AmazonDynamoDBException("Invalid FilterExpression") { ErrorCode = "ValidationException" }, Region, "Scan",
            ConnectionStage.AwsRequest, "DynamoDB request: Invalid FilterExpression");
        foreach (var code in new[] { "ProvisionedThroughputExceededException", "ThrottlingException", "RequestLimitExceeded" })
        {
            data.Add(new AmazonDynamoDBException("Throttled") { ErrorCode = code }, Region, "Query", ConnectionStage.AwsRequest,
                $"DynamoDB request: DynamoDB is throttling requests ({code}): wait a moment, then retry.");
        }

        // Anything else that is not a network failure is a failed request, never a "database connection" failure.
        data.Add(new AmazonDynamoDBException("Internal error") { ErrorCode = "InternalServerError" }, Region, "Scan",
            ConnectionStage.AwsRequest, "DynamoDB request: Internal error");
        foreach (var op in new[] { "PutItem", "UpdateItem", "DeleteItem" })
        {
            data.Add(new AmazonDynamoDBException("m") { ErrorCode = "AccessDeniedException" }, Region, op, ConnectionStage.AwsPermission,
                $"AWS permission: These credentials lack the permission dynamodb:{op}.");
            data.Add(new HttpRequestException("refused"), Region, op, ConnectionStage.AwsEndpoint,
                "AWS region or endpoint: Cannot reach DynamoDB at eu-west-3: refused The write may have been applied: reload the item to check.");
            data.Add(new AmazonDynamoDBException("Item size has exceeded the maximum allowed size") { ErrorCode = "ValidationException" },
                Region, op, ConnectionStage.AwsRequest, "DynamoDB request: Item size has exceeded the maximum allowed size");
            data.Add(new AmazonDynamoDBException("m") { ErrorCode = "ItemCollectionSizeLimitExceededException" }, Region, op,
                ConnectionStage.AwsRequest, "DynamoDB request: This item collection is at its 10 GB limit.");
        }

        data.Add(new InvalidDataException("boom"), Region, "Scan", ConnectionStage.AwsRequest, "DynamoDB request: boom");
        return data;
    }

    [Theory]
    [InlineData("ValidationException", "Statement wasn't well formed", "SELECT * FORM t", ConnectionStage.AwsRequest,
        "DynamoDB request: PartiQL: Statement wasn't well formed")]
    [InlineData("AccessDeniedException", "denied", "SELECT * FROM \"orders\"", ConnectionStage.AwsPermission,
        "AWS permission: These credentials lack the permission dynamodb:PartiQLSelect on the table \"orders\".")]
    [InlineData("AccessDeniedException", "denied", "delete from orders where pk='a'", ConnectionStage.AwsPermission,
        "AWS permission: These credentials lack the permission dynamodb:PartiQLDelete on the table \"orders\".")]
    [InlineData("ResourceNotFoundException", "Requested resource not found", "SELECT * FROM missing", ConnectionStage.AwsRequest,
        "DynamoDB request: The table \"missing\" was not found: Requested resource not found")]
    [InlineData("ConditionalCheckFailedException", "cond", "UPDATE \"t\" SET a = 1 WHERE pk = 'a'", ConnectionStage.AwsRequest,
        "DynamoDB request: PartiQL: no item matches this key, nothing was changed.")]
    [InlineData("ConditionalCheckFailedException", "cond", "DELETE FROM \"t\" WHERE pk = 'a'", ConnectionStage.AwsRequest,
        "DynamoDB request: PartiQL: no item matches this key, nothing was changed.")]
    [InlineData("ConditionalCheckFailedException", "cond", "INSERT INTO \"t\" VALUE {'pk': 'a'}", ConnectionStage.AwsRequest,
        "DynamoDB request: PartiQL: an item with this key already exists, nothing was changed.")]
    [InlineData("DuplicateItemException", "dup", "INSERT INTO \"t\" VALUE {'pk': 'a'}", ConnectionStage.AwsRequest,
        "DynamoDB request: PartiQL: an item with this key already exists, nothing was changed.")]
    [InlineData("ThrottlingException", "slow", "SELECT * FROM t", ConnectionStage.AwsRequest,
        "DynamoDB request: DynamoDB is throttling requests (ThrottlingException): wait a moment, then retry.")]
    public void PartiQlErrors_Classify(string code, string text, string statement, ConnectionStage stage, string message)
    {
        var error = new AmazonDynamoDBException(text) { ErrorCode = code };

        var ex = DynamoDbErrors.Classify(error, Region, "ExecuteStatement", statement);

        Assert.Equal(stage, ex.Stage);
        Assert.Equal(message, ex.Message);
        Assert.Same(error, ex.InnerException);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Errors_Classify(Exception error, AwsConfig aws, string operation, ConnectionStage stage, string message)
    {
        var ex = DynamoDbErrors.Classify(error, aws, operation);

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
