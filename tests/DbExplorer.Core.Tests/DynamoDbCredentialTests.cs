using Amazon.Runtime.CredentialManagement;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AwsEnvironmentCollection
{
    public const string Name = "AwsEnvironment";
}

/// <summary>
/// The AWS SDK reads AWS_CONFIG_FILE and AWS_SHARED_CREDENTIALS_FILE once per process (static defaults of
/// <c>SharedCredentialsFile</c>). This module initializer points both at a sandbox before any test can touch the SDK, so no
/// test in this assembly ever reads the developer's real ~/.aws, whatever the test order.
/// </summary>
internal static class AwsSandbox
{
    public static readonly string Dir = Path.Combine(Path.GetTempPath(), "dbx-aws-" + Guid.NewGuid().ToString("N"));
    public static readonly string ConfigFile = Path.Combine(Dir, "config");
    public static readonly string CredentialsFile = Path.Combine(Dir, "credentials");

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(ConfigFile, "");
        File.WriteAllText(CredentialsFile, "");
        Environment.SetEnvironmentVariable("AWS_CONFIG_FILE", ConfigFile);
        Environment.SetEnvironmentVariable("AWS_SHARED_CREDENTIALS_FILE", CredentialsFile);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Dir, recursive: true); }
            catch (IOException) { /* best effort */ }
        };
    }
}

/// <summary>
/// Writes the sandbox AWS config and credentials files, points both variables at them and clears the other AWS variables,
/// restoring every variable on dispose.
/// </summary>
internal sealed class AwsEnvironmentScope : IDisposable
{
    private static readonly string[] Variables =
    [
        "AWS_CONFIG_FILE", "AWS_SHARED_CREDENTIALS_FILE", "AWS_ACCESS_KEY_ID", "AWS_SECRET_ACCESS_KEY", "AWS_SESSION_TOKEN",
        "AWS_PROFILE", "AWS_DEFAULT_PROFILE", "AWS_REGION", "AWS_DEFAULT_REGION",
    ];

    private readonly Dictionary<string, string?> _saved = new();

    public AwsEnvironmentScope(string config = "", string credentials = "")
    {
        foreach (var name in Variables)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }

        File.WriteAllText(ConfigFile, config);
        File.WriteAllText(CredentialsFile, credentials);
        Environment.SetEnvironmentVariable("AWS_CONFIG_FILE", ConfigFile);
        Environment.SetEnvironmentVariable("AWS_SHARED_CREDENTIALS_FILE", CredentialsFile);
    }

    public string ConfigFile => AwsSandbox.ConfigFile;
    public string CredentialsFile => AwsSandbox.CredentialsFile;

    public CredentialProfileStoreChain Profiles => new(CredentialsFile);

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
            Environment.SetEnvironmentVariable(name, value);
        File.WriteAllText(ConfigFile, "");
        File.WriteAllText(CredentialsFile, "");
    }
}

[Collection(AwsEnvironmentCollection.Name)]
public class DynamoDbCredentialTests
{
    private static ConnectionConfig Config(AwsConfig? aws, string? user = null) =>
        new(Guid.NewGuid(), "dynamo", DbKind.DynamoDb, null, null, null, aws?.Region ?? "", user, null, false, false, true)
        {
            Aws = aws,
        };

    [Fact]
    public void Resolve_MissingSettings_SaysSo()
    {
        using var env = new AwsEnvironmentScope();

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(Config(null), null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal("AWS credentials: The DynamoDB settings are missing: edit the connection.", ex.Message);
    }

    [Fact]
    public void Resolve_Local_UsesDummyKeys()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.Local, null, "http://127.0.0.1:8000"));

        var (credentials, region) = AwsCredentialSource.Resolve(cfg, null, env.Profiles);

        Assert.Equal("local", credentials.GetCredentials().AccessKey);
        Assert.Equal("local", credentials.GetCredentials().SecretKey);
        Assert.Equal("eu-west-3", region);
    }

    [Fact]
    public void Resolve_Local_EmptyRegion_SignsWithUsEast1()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("", AwsAuthKind.Local, null, "http://127.0.0.1:8000"));

        var (_, region) = AwsCredentialSource.Resolve(cfg, null, env.Profiles);

        Assert.Equal(AwsRegions.LocalSigningRegion, region);
    }

    [Fact]
    public void Resolve_Local_WithoutEndpoint_FailsAtTheEndpointStage()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("", AwsAuthKind.Local));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
        Assert.Equal("AWS region or endpoint: A local emulator needs an endpoint, e.g. http://127.0.0.1:8000.", ex.Message);
    }

    [Fact]
    public void Resolve_InvalidEndpoint_FailsAtTheEndpointStage()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, null, "ftp://x"), user: "AKIA");

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, "secret", env.Profiles));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
        Assert.Equal("AWS region or endpoint: " + AwsEndpoint.FormatError, ex.Message);
    }

    [Fact]
    public void Resolve_AccessKeys_UsesUserAndSecret()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys), user: "AKIAUSER");

        var (credentials, region) = AwsCredentialSource.Resolve(cfg, "the-secret", env.Profiles);

        Assert.Equal("AKIAUSER", credentials.GetCredentials().AccessKey);
        Assert.Equal("the-secret", credentials.GetCredentials().SecretKey);
        Assert.Equal("eu-west-3", region);
    }

    [Theory]
    [InlineData("AKIAUSER", null)]
    [InlineData("AKIAUSER", "")]
    [InlineData(null, "secret")]
    [InlineData(" ", "secret")]
    public void Resolve_AccessKeys_Missing_SaysWhat(string? user, string? secret)
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys), user);

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, secret, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal("AWS credentials: Access keys need an access key ID and a secret access key.", ex.Message);
    }

    [Fact]
    public void Resolve_AccessKeys_NoRegionNoEndpoint_FailsAtTheEndpointStage()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("", AwsAuthKind.AccessKeys), user: "AKIAUSER");

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, "secret", env.Profiles));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
    }

    [Fact]
    public void Resolve_Profile_ReadsTheNamedProfile_NotTheDefaultChain()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile a]\nregion = eu-west-3\n",
            credentials: "[a]\naws_access_key_id = AKIAFILE\naws_secret_access_key = filesecret\n");
        Environment.SetEnvironmentVariable("AWS_ACCESS_KEY_ID", "AKIAENV");
        Environment.SetEnvironmentVariable("AWS_SECRET_ACCESS_KEY", "envsecret");
        Environment.SetEnvironmentVariable("AWS_PROFILE", "other");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "a"));

        var (credentials, region) = AwsCredentialSource.Resolve(cfg, null, new CredentialProfileStoreChain(env.CredentialsFile));

        Assert.Equal("AKIAFILE", credentials.GetCredentials().AccessKey);
        Assert.Equal("eu-west-3", region);
    }

    [Fact]
    public void Resolve_Profile_RegionFieldWinsOverTheProfile()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile a]\nregion = eu-west-3\n",
            credentials: "[a]\naws_access_key_id = AKIAFILE\naws_secret_access_key = filesecret\n");
        var cfg = Config(new AwsConfig("us-west-2", AwsAuthKind.Profile, "a"));

        var (_, region) = AwsCredentialSource.Resolve(cfg, null, env.Profiles);

        Assert.Equal("us-west-2", region);
    }

    [Fact]
    public void Resolve_UnknownProfile_SaysSo()
    {
        using var env = new AwsEnvironmentScope(credentials: "[a]\naws_access_key_id = AKIAFILE\naws_secret_access_key = s\n");
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "nope"));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal("AWS credentials: The AWS profile \"nope\" was not found in your AWS config files.", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Resolve_NoProfileName_AsksForOne(string? profile)
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.Profile, profile));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal("AWS credentials: Choose an AWS profile.", ex.Message);
    }

    [Fact]
    public void Resolve_ProfileWithoutRegion_AndNoRegionField_FailsAtTheEndpointStage_WithoutAClient()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile a]\noutput = json\n",
            credentials: "[a]\naws_access_key_id = AKIAFILE\naws_secret_access_key = s\n");
        Environment.SetEnvironmentVariable("AWS_REGION", "us-east-2");   // the default chain's region must not be used either
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "a"));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
        Assert.Equal(
            "AWS region or endpoint: No AWS region: choose one in the connection settings (the profile \"a\" has none).",
            ex.Message);
    }

    private const string RoleArnText = "arn:aws:iam::123456789012:role/reader";
    private const string Secret = "SECRET-never-in-a-message";

    private static AwsRoleCredentials Role(AwsCredentialsResult r) => Assert.IsType<AwsRoleCredentials>(r.Credentials);

    private readonly record struct AwsCredentialsResult(Amazon.Runtime.AWSCredentials Credentials, string Region);

    private static AwsCredentialsResult Resolve(ConnectionConfig cfg, string? secret, AwsEnvironmentScope env)
    {
        var (c, r) = AwsCredentialSource.Resolve(cfg, secret, env.Profiles);
        return new AwsCredentialsResult(c, r);
    }

    [Fact]
    public void Resolve_AccessKeysWithRoleArn_BuildsRoleCredentialsWithoutCallingSts()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, RoleArn: " " + RoleArnText + " "), user: "AKIAX");

        var role = Role(Resolve(cfg, Secret, env));

        Assert.Equal(RoleArnText, role.RoleArn);
        Assert.Equal("dbExplorer", AwsRoleCredentials.SessionName);
        Assert.Equal("eu-west-3", role.StsConfig.RegionEndpoint.SystemName);
        Assert.Null(role.StsConfig.ServiceURL);
        Assert.True(role.StsConfig.IgnoreConfiguredEndpointUrls);
        Assert.Equal(3600, role.DurationSeconds);
        Assert.Equal("AKIAX", role.Source.GetCredentials().AccessKey);
    }

    [Fact]
    public void Resolve_RoleWithEndpoint_SetsTheStsServiceUrl()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, Endpoint: "http://127.0.0.1:4566", RoleArn: RoleArnText), user: "AKIAX");

        var role = Role(Resolve(cfg, Secret, env));

        Assert.StartsWith("http://127.0.0.1:4566", role.StsConfig.ServiceURL);
        Assert.Equal("eu-west-3", role.StsConfig.AuthenticationRegion);
    }

    [Fact]
    public void Resolve_NoRoleArn_ReturnsTheKeysDirectly()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, RoleArn: "  "), user: "AKIAX");

        Assert.IsType<Amazon.Runtime.BasicAWSCredentials>(Resolve(cfg, Secret, env).Credentials);
    }

    [Fact]
    public void Resolve_LocalWithRoleArn_IsRefused()
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("", AwsAuthKind.Local, null, "http://127.0.0.1:8000", RoleArnText));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal("AWS credentials: A local emulator does not assume roles.", ex.Message);
    }

    [Theory]
    [InlineData("reader")]
    [InlineData("arn:aws:iam::12345678901:role/reader")]
    [InlineData("arn:aws:sts::123456789012:role/reader")]
    public void Resolve_InvalidRoleArn_IsRefusedWithoutLeakingTheSecret(string arn)
    {
        using var env = new AwsEnvironmentScope();
        var cfg = Config(new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, RoleArn: arn), user: "AKIAX");

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, Secret, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal($"AWS credentials: The role ARN \"{arn}\" is not valid: expected arn:aws:iam::123456789012:role/name.", ex.Message);
        Assert.DoesNotContain(Secret, ex.Message);
    }

    [Fact]
    public void Resolve_ProfileWithRoleAndStaticSource_RebuildsTheRoleWithTheProfileRegion()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile base]\nregion = eu-west-3\n\n[profile r]\nregion = eu-west-1\n"
                    + $"role_arn = {RoleArnText}\nsource_profile = base\nexternal_id = ext-1\n",
            credentials: "[base]\naws_access_key_id = AKIABASE\naws_secret_access_key = s\n");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "r"));

        var result = Resolve(cfg, null, env);
        var role = Role(result);

        Assert.Equal("eu-west-1", result.Region);
        Assert.Equal(RoleArnText, role.RoleArn);
        Assert.Equal("eu-west-1", role.StsConfig.RegionEndpoint.SystemName);
        Assert.Equal("AKIABASE", role.Source.GetCredentials().AccessKey);
    }

    [Fact]
    public void Resolve_ProfileRoleWithoutRegion_FailsBeforeAnyCredentialWork()
    {
        using var env = new AwsEnvironmentScope(
            config: $"[profile base]\nregion = eu-west-3\n\n[profile r]\nrole_arn = {RoleArnText}\nsource_profile = base\n",
            credentials: "[base]\naws_access_key_id = AKIABASE\naws_secret_access_key = s\n");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "r"));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
    }

    [Fact]
    public void Resolve_ProfileWithMfa_SaysSo()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile base]\nregion = eu-west-3\n\n[profile r]\nregion = eu-west-3\n"
                    + $"role_arn = {RoleArnText}\nsource_profile = base\nmfa_serial = arn:aws:iam::123456789012:mfa/me\n",
            credentials: "[base]\naws_access_key_id = AKIABASE\naws_secret_access_key = s\n");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "r"));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(ConnectionStage.AwsCredentials, ex.Stage);
        Assert.Equal(
            "AWS credentials: The AWS profile \"r\" needs an MFA code (mfa_serial), which dbExplorer does not support yet.",
            ex.Message);
    }

    [Fact]
    public void Resolve_ProfileWithWebIdentity_IsRefused()
    {
        var token = Path.Combine(AwsSandbox.Dir, "token");
        File.WriteAllText(token, "t");
        using var env = new AwsEnvironmentScope(
            config: $"[profile web]\nregion = eu-west-3\nrole_arn = {RoleArnText}\nweb_identity_token_file = {token}\n");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "web"));

        var ex = Assert.Throws<ConnectionStageException>(() => AwsCredentialSource.Resolve(cfg, null, env.Profiles));

        Assert.Equal(
            "AWS credentials: The AWS profile \"web\" uses a web identity role, which dbExplorer does not support.", ex.Message);
    }

    [Fact]
    public void Resolve_RoleOverAProfile_AssumesWithTheProfileCredentials()
    {
        using var env = new AwsEnvironmentScope(
            config: "[profile base]\nregion = eu-west-3\n",
            credentials: "[base]\naws_access_key_id = AKIABASE\naws_secret_access_key = s\n");
        var cfg = Config(new AwsConfig("", AwsAuthKind.Profile, "base", RoleArn: RoleArnText));

        var role = Role(Resolve(cfg, null, env));

        Assert.Equal("eu-west-3", role.StsConfig.RegionEndpoint.SystemName);
        Assert.Equal("AKIABASE", role.Source.GetCredentials().AccessKey);
    }

    [Fact]
    public void ClientConfig_SetsTheRegion()
    {
        var config = AwsCredentialSource.ClientConfig(new AwsConfig("eu-west-3"), "eu-west-3");

        Assert.Equal("eu-west-3", config.RegionEndpoint.SystemName);
        Assert.Null(config.ServiceURL);
        Assert.Equal(TimeSpan.FromSeconds(15), config.Timeout);
        Assert.Equal(2, config.MaxErrorRetry);
    }

    [Fact]
    public void ClientConfig_WithEndpoint_SetsServiceUrlAndSigningRegion()
    {
        var config = AwsCredentialSource.ClientConfig(
            new AwsConfig("", AwsAuthKind.Local, null, "http://localhost:8000"), AwsRegions.LocalSigningRegion);

        Assert.StartsWith("http://127.0.0.1:8000", config.ServiceURL);
        Assert.Equal("us-east-1", config.AuthenticationRegion);
        Assert.Equal(TimeSpan.FromSeconds(15), config.Timeout);
        Assert.Equal(2, config.MaxErrorRetry);
    }

    [Fact]
    public void SsoPackages_AreShippedWithCore()
    {
        Assert.NotNull(Type.GetType("Amazon.SSO.AmazonSSOClient, AWSSDK.SSO"));
        Assert.NotNull(Type.GetType("Amazon.SSOOIDC.AmazonSSOOIDCClient, AWSSDK.SSOOIDC"));
    }
}
