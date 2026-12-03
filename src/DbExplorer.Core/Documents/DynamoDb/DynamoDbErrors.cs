using System.Net.Sockets;
using Amazon.Runtime;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>Turns AWS SDK failures into connection errors that name the failing step.</summary>
internal static class DynamoDbErrors
{
    private static readonly HashSet<string> CredentialCodes = new(StringComparer.Ordinal)
    {
        "UnrecognizedClientException", "InvalidSignatureException", "ExpiredTokenException", "IncompleteSignature",
        "MissingAuthenticationToken", "InvalidClientTokenId",
    };

    /// <summary>The expired sign-in hint; without a profile name it names none (a Profile source always has one).</summary>
    public static string SsoSignInExpired(string? profile) => string.IsNullOrWhiteSpace(profile)
        ? "Your AWS sign-in has expired. Run \"aws sso login\" in a terminal, then retry."
        : $"Your AWS sign-in has expired. Run \"aws sso login --profile {profile.Trim()}\" in a terminal, then retry.";

    /// <summary>
    /// The text for a profile the SDK cannot use because it needs an assembly we do not ship, or null when
    /// <paramref name="e"/> is not that. The SDK throws this from <c>TryGetAWSCredentials</c> instead of returning false.
    /// </summary>
    public static string? UnshippedAssembly(Exception e, string profile)
    {
        if (e is not InvalidOperationException) return null;
        if (e.Message.Contains("AWSSDK.SecurityToken", StringComparison.Ordinal))
            return $"The AWS profile \"{profile}\" assumes a role (role_arn), which dbExplorer does not support yet.";
        if (e.Message.Contains("AWSSDK.Signin", StringComparison.Ordinal))
            return $"The AWS profile \"{profile}\" uses console sign-in (aws login), which dbExplorer does not support yet.";
        return null;
    }

    private static readonly HashSet<string> ThrottleCodes = new(StringComparer.Ordinal)
    {
        "ProvisionedThroughputExceededException", "ThrottlingException", "RequestLimitExceeded",
    };

    /// <summary>
    /// Classifies <paramref name="e"/>. The caller filters out a cancellation it asked for: any cancellation that reaches
    /// here is the SDK's own timeout. Never <c>ConnectionStageException.Database</c>, which only knows SQL providers.
    /// </summary>
    /// <param name="operation">The DynamoDB call that failed (<c>ListTables</c>, <c>DescribeTable</c>, <c>Scan</c>, <c>Query</c>): the permission to name.</param>
    public static ConnectionStageException Classify(Exception e, AwsConfig aws, string operation)
    {
        if (e is ConnectionStageException stage) return stage;

        if (e is AmazonServiceException { ErrorCode: { } code })
        {
            if (CredentialCodes.Contains(code))
                return new ConnectionStageException(ConnectionStage.AwsCredentials,
                    $"AWS refused the credentials ({code}): check the access keys or sign in again.", e);
            if (code == "AccessDeniedException")
                return new ConnectionStageException(ConnectionStage.AwsPermission,
                    $"These credentials lack the permission dynamodb:{operation}.", e);
            if (code == "ResourceNotFoundException")
                return new ConnectionStageException(ConnectionStage.AwsRequest, $"The table was not found: {e.Message}", e);
            if (code == "ValidationException")
                return new ConnectionStageException(ConnectionStage.AwsRequest, e.Message, e);
            if (ThrottleCodes.Contains(code))
                return new ConnectionStageException(ConnectionStage.AwsRequest,
                    $"DynamoDB is throttling requests ({code}): wait a moment, then retry.", e);
        }

        // No fallback name: a Profile source always names its profile, and guessing "default" would point elsewhere.
        var profile = string.IsNullOrWhiteSpace(aws.Profile) ? null : aws.Profile.Trim();
        if (Chain(e).Any(x => x.Message.Contains("SSO Token", StringComparison.OrdinalIgnoreCase)))
            return new ConnectionStageException(ConnectionStage.AwsCredentials, SsoSignInExpired(profile), e);

        // Only a named profile can need an assembly we do not ship (role or console sign-in).
        if (profile is not null
            && Chain(e).Select(x => UnshippedAssembly(x, profile)).FirstOrDefault(m => m is not null) is { } unshipped)
            return new ConnectionStageException(ConnectionStage.AwsCredentials, unshipped, e);

        // The SDK may wrap a network failure in an AmazonServiceException without an error code: look down the chain.
        if (Chain(e).Any(IsNetwork))
            return new ConnectionStageException(ConnectionStage.AwsEndpoint,
                $"Cannot reach DynamoDB at {Target(aws)}: {e.GetBaseException().Message.Trim()}", e);

        return new ConnectionStageException(ConnectionStage.AwsRequest, e.Message, e);
    }

    private static bool IsNetwork(Exception e) =>
        e is HttpRequestException or SocketException or TimeoutException or OperationCanceledException
        || e.Message.Contains("No RegionEndpoint or ServiceURL", StringComparison.Ordinal);

    private static string Target(AwsConfig aws)
    {
        if (!string.IsNullOrWhiteSpace(aws.Endpoint))
            return AwsEndpoint.Check(aws.Endpoint).Url ?? aws.Endpoint.Trim();
        return string.IsNullOrWhiteSpace(aws.Region) ? "the profile's region" : aws.Region.Trim();
    }

    private static IEnumerable<Exception> Chain(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
            yield return x;
    }
}
