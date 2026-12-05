namespace DbExplorer.Core.Model;

/// <summary>How a DynamoDB connection gets its AWS credentials. Persisted by name.</summary>
public enum AwsAuthKind
{
    /// <summary>A named profile of the shared AWS config files (SSO, role and static keys included).</summary>
    Profile,

    /// <summary>An access key id (stored in the connection's user) and secret (its protected password).</summary>
    AccessKeys,

    /// <summary>Dummy credentials for DynamoDB Local or another emulator; nothing is looked up.</summary>
    Local,
}

/// <summary>
/// The DynamoDB settings of a connection. A connection of any other kind has none.
/// </summary>
/// <param name="Region">Empty: the profile's region (Profile), or the signing default (Local, or a custom endpoint).</param>
/// <param name="Profile">Profile name, required by a Profile source (even "default" is named); null for the other sources.</param>
/// <param name="Endpoint">Custom endpoint (DynamoDB Local, LocalStack); null: the AWS service endpoint of the region.</param>
/// <param name="RoleArn">IAM role assumed with the credentials of the source (Profile or AccessKeys); null: they are used directly. Never used with Local.</param>
public sealed record AwsConfig(
    string Region = "",
    AwsAuthKind Auth = AwsAuthKind.Profile,
    string? Profile = null,
    string? Endpoint = null,
    string? RoleArn = null);
