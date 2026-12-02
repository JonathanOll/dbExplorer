using Amazon;
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using Amazon.Runtime.CredentialManagement;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>
/// Resolves the credentials and region of a DynamoDB connection from its own settings only. The AWS default chain (env
/// variables, AWS_PROFILE, instance metadata) is never consulted: a connection must reach the account it names.
/// </summary>
internal static class AwsCredentialSource
{
    /// <summary>
    /// The credentials and signing region. No network: an SSO exchange happens on the first <c>GetCredentialsAsync</c>.
    /// Every failure is a <see cref="ConnectionStageException"/>.
    /// </summary>
    public static (AWSCredentials Credentials, string Region) Resolve(
        ConnectionConfig c, string? secret, CredentialProfileStoreChain? profiles = null)
    {
        var aws = c.Aws ?? throw new ConnectionStageException(ConnectionStage.AwsCredentials,
            "The DynamoDB settings are missing: edit the connection.");
        var region = aws.Region.Trim();
        var hasEndpoint = !string.IsNullOrWhiteSpace(aws.Endpoint);
        if (hasEndpoint && AwsEndpoint.Check(aws.Endpoint).Error is { } endpointError)
            throw new ConnectionStageException(ConnectionStage.AwsEndpoint, endpointError);

        switch (aws.Auth)
        {
            case AwsAuthKind.Local:
                if (!hasEndpoint)
                    throw new ConnectionStageException(ConnectionStage.AwsEndpoint,
                        "A local emulator needs an endpoint, e.g. http://127.0.0.1:8000.");
                return (new BasicAWSCredentials("local", "local"), region.Length > 0 ? region : AwsRegions.LocalSigningRegion);

            case AwsAuthKind.AccessKeys:
                if (string.IsNullOrWhiteSpace(c.User) || string.IsNullOrEmpty(secret))
                    throw new ConnectionStageException(ConnectionStage.AwsCredentials,
                        "Access keys need an access key ID and a secret access key.");
                return (new BasicAWSCredentials(c.User.Trim(), secret), RegionOrFail(region, hasEndpoint, null));

            default:
                return FromProfile(aws, region, hasEndpoint, profiles ?? new CredentialProfileStoreChain());
        }
    }

    private static (AWSCredentials, string) FromProfile(
        AwsConfig aws, string region, bool hasEndpoint, CredentialProfileStoreChain profiles)
    {
        var name = aws.Profile?.Trim();
        if (string.IsNullOrEmpty(name))
            throw new ConnectionStageException(ConnectionStage.AwsCredentials, "Choose an AWS profile.");

        if (!profiles.TryGetProfile(name, out var profile))
            throw new ConnectionStageException(ConnectionStage.AwsCredentials,
                $"The AWS profile \"{name}\" was not found in your AWS config files.");

        // Before the credentials: a profile without a region must fail here, not let the SDK probe instance metadata.
        // sso_region is where the sign-in happens, not where the tables are, so it is not a fallback.
        var resolvedRegion = region.Length > 0 ? region : profile.Region?.SystemName ?? "";
        resolvedRegion = RegionOrFail(resolvedRegion, hasEndpoint, name);

        AWSCredentials? credentials;
        try
        {
            if (!profiles.TryGetAWSCredentials(name, out credentials))
                credentials = null;
        }
        catch (InvalidOperationException e)
        {
            throw new ConnectionStageException(ConnectionStage.AwsCredentials,
                DynamoDbErrors.UnshippedAssembly(e, name) ?? e.Message, e);
        }

        if (credentials is null)
            throw new ConnectionStageException(ConnectionStage.AwsCredentials,
                $"The AWS profile \"{name}\" has no credentials dbExplorer can use.");

        // SDK 4.1 builds role credentials without AWSSDK.SecurityToken and only fails on their first use: say it now.
        if (credentials is AssumeRoleAWSCredentials or AssumeRoleWithWebIdentityCredentials)
            throw new ConnectionStageException(ConnectionStage.AwsCredentials,
                $"The AWS profile \"{name}\" assumes a role (role_arn), which dbExplorer does not support yet.");
        return (credentials, resolvedRegion);
    }

    // A custom endpoint still signs with a region: the emulator default when none is given.
    private static string RegionOrFail(string region, bool hasEndpoint, string? profile)
    {
        if (region.Length > 0) return region;
        if (hasEndpoint) return AwsRegions.LocalSigningRegion;
        throw new ConnectionStageException(ConnectionStage.AwsEndpoint, profile is null
            ? "No AWS region: choose one in the connection settings."
            : $"No AWS region: choose one in the connection settings (the profile \"{profile}\" has none).");
    }

    /// <summary>
    /// The client settings: always an explicit region (or endpoint plus signing region), so the SDK never looks one up, and a
    /// 15 s timeout with two retries. The SDK defaults (about 100 s, with retries) would leave a black-holed endpoint on
    /// "Connecting..." far longer than the relational drivers.
    /// </summary>
    public static AmazonDynamoDBConfig ClientConfig(AwsConfig aws, string region)
    {
        var config = new AmazonDynamoDBConfig
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxErrorRetry = 2,
            // AWS_ENDPOINT_URL or a profile's endpoint_url must not redirect a connection that names its own target.
            IgnoreConfiguredEndpointUrls = true,
        };
        if (!string.IsNullOrWhiteSpace(aws.Endpoint))
        {
            var check = AwsEndpoint.Check(aws.Endpoint);
            config.ServiceURL = check.Url ?? throw new ConnectionStageException(ConnectionStage.AwsEndpoint, check.Error!);
            config.AuthenticationRegion = region;
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        return config;
    }
}
