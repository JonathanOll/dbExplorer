using Amazon;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>
/// Role credentials with an STS client we configure ourselves. The SDK's own <c>AssumeRoleAWSCredentials</c> builds its STS
/// client with the default region lookup, which can probe instance metadata (a slow first call); this one always has an
/// explicit region or endpoint. Lives here so AWSSDK.SecurityToken is only touched when a role is really assumed.
/// </summary>
internal sealed class AwsRoleCredentials : RefreshingAWSCredentials
{
    /// <summary>Constant on purpose: it shows in CloudTrail and carries no user data.</summary>
    public const string SessionName = "dbExplorer";

    private readonly string? _externalId;

    private AwsRoleCredentials(AWSCredentials source, string roleArn, AmazonSecurityTokenServiceConfig config,
        string? externalId, int durationSeconds)
    {
        Source = source;
        RoleArn = roleArn;
        StsConfig = config;
        _externalId = externalId;
        DurationSeconds = durationSeconds;
    }

    public AWSCredentials Source { get; }
    public string RoleArn { get; }
    public AmazonSecurityTokenServiceConfig StsConfig { get; }
    public int DurationSeconds { get; }

    /// <summary>No network: STS is called on the first <c>GetCredentialsAsync</c>.</summary>
    public static AwsRoleCredentials From(AWSCredentials source, string roleArn, string region, string? endpointUrl,
        string? externalId = null, int? durationSeconds = null)
    {
        var config = new AmazonSecurityTokenServiceConfig
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxErrorRetry = 2,
            IgnoreConfiguredEndpointUrls = true,
        };
        if (!string.IsNullOrWhiteSpace(endpointUrl))
        {
            config.ServiceURL = endpointUrl;
            config.AuthenticationRegion = region;
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        return new AwsRoleCredentials(source, roleArn, config, externalId, durationSeconds ?? 3600);
    }

    /// <summary>
    /// Rebuilds a role the SDK resolved from a profile with our STS settings, following chained roles
    /// (a <c>source_profile</c> that is itself a role). The caller has already refused MFA.
    /// </summary>
    public static AWSCredentials Rewrap(AssumeRoleAWSCredentials role, string region, string? endpointUrl)
    {
        var source = role.SourceCredentials is AssumeRoleAWSCredentials inner
            ? Rewrap(inner, region, endpointUrl)
            : role.SourceCredentials;
        return From(source, role.RoleArn, region, endpointUrl, role.Options?.ExternalId, role.Options?.DurationSeconds);
    }

    protected override CredentialsRefreshState GenerateNewCredentials() =>
        GenerateNewCredentialsAsync().GetAwaiter().GetResult();

    protected override async Task<CredentialsRefreshState> GenerateNewCredentialsAsync()
    {
        using var sts = new AmazonSecurityTokenServiceClient(Source, StsConfig);
        try
        {
            var response = await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = RoleArn,
                RoleSessionName = SessionName,
                DurationSeconds = DurationSeconds,
                ExternalId = string.IsNullOrEmpty(_externalId) ? null : _externalId,
            }).ConfigureAwait(false);
            var c = response.Credentials;
            return new CredentialsRefreshState(new ImmutableCredentials(c.AccessKeyId, c.SecretAccessKey, c.SessionToken),
                c.Expiration!.Value.ToUniversalTime());
        }
        catch (AmazonServiceException e) when (e.ErrorCode == "AccessDenied")
        {
            throw new ConnectionStageException(ConnectionStage.AwsCredentials, DynamoDbErrors.RoleNotAssumed(RoleArn, e.Message), e);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Source is IDisposable d) d.Dispose();
    }
}
