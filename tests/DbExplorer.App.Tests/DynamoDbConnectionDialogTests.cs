using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.Tests;

/// <summary>The connection dialog for Amazon DynamoDB: region, credentials source and the optional endpoint.</summary>
public class DynamoDbConnectionDialogTests : IDisposable
{
    private readonly TreeFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    // A fake profile list: no real ~/.aws content is read by a test.
    private static readonly IReadOnlyList<AwsProfileInfo> Profiles =
        [new("default", "us-east-1"), new("dev-sso", "eu-west-3"), new("no-region", null)];

    private ConnectionDialogViewModel Dialog(
        ConnectionConfig? existing = null, Func<ConnectionConfig, string?, CancellationToken, Task>? test = null) =>
        new(_fx.Protector, [], [], existing, test, () => Profiles);

    private ConnectionDialogViewModel NewDynamo()
    {
        var vm = Dialog();
        vm.Name = "orders";
        vm.Kind = DbKind.DynamoDb;
        return vm;
    }

    private static ConnectionConfig Dynamo(AwsConfig aws, bool readOnly = true, string? user = null, string? protectedPassword = null) =>
        new(Guid.NewGuid(), "orders", DbKind.DynamoDb, null, null, null, aws.Region, user, protectedPassword, false, false, readOnly)
        {
            Aws = aws,
        };

    [Fact]
    public void NewDialog_OffersDynamoDb_Last()
    {
        var vm = Dialog();

        Assert.Equal([DbKind.Postgres, DbKind.SqlServer, DbKind.MySql, DbKind.Sqlite, DbKind.DynamoDb], vm.Kinds);
    }

    [Fact]
    public void Edit_OffersOnlyKindsOfTheSameFamily()
    {
        var postgres = TreeFixture.Conn("pg", database: "shop", kind: DbKind.Postgres);
        Assert.DoesNotContain(DbKind.DynamoDb, Dialog(postgres).Kinds);

        var dynamo = Dynamo(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"));
        Assert.Equal([DbKind.DynamoDb], Dialog(dynamo).Kinds);
    }

    [Fact]
    public void FieldsPerSource()
    {
        var vm = NewDynamo();

        Assert.True(vm.IsDocument);
        Assert.False(vm.IsNetwork);
        Assert.False(vm.ShowSsh);
        Assert.False(vm.ShowTls);
        Assert.False(vm.IsSqlServer);
        Assert.Equal("", vm.PortWatermark);

        vm.AwsAuth = AwsAuthKind.Profile;
        Assert.True(vm.ShowAwsProfile);
        Assert.False(vm.ShowUser);
        Assert.False(vm.ShowPassword);

        vm.AwsAuth = AwsAuthKind.AccessKeys;
        Assert.False(vm.ShowAwsProfile);
        Assert.True(vm.ShowUser);
        Assert.True(vm.ShowPassword);
        Assert.Equal("Access key _ID", vm.UserLabel);
        Assert.Equal("_Secret access key", vm.PasswordLabel);

        vm.AwsAuth = AwsAuthKind.Local;
        Assert.True(vm.ShowAwsAdvanced);
        Assert.False(vm.ShowUser);
        Assert.False(vm.ShowPassword);
        Assert.Equal(["default", "dev-sso", "no-region"], vm.AwsProfileNames);
        Assert.Equal(3, vm.AwsAuthOptions.Count);
    }

    [Fact]
    public void ReadOnly_IsOnByDefault_ForANewDynamoDbConnection()
    {
        var vm = Dialog();
        Assert.False(vm.ReadOnly);

        vm.Kind = DbKind.DynamoDb;
        Assert.True(vm.ReadOnly);
        vm.Kind = DbKind.Postgres;
        Assert.False(vm.ReadOnly);

        vm.Kind = DbKind.DynamoDb;
        vm.ReadOnly = false;
        vm.Kind = DbKind.Postgres;
        vm.Kind = DbKind.DynamoDb;
        Assert.False(vm.ReadOnly);

        var edited = Dialog(Dynamo(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"), readOnly: false));
        Assert.False(edited.ReadOnly);
    }

    [Fact]
    public void Region_IsRequired_UnlessAnEndpointIsSet()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "no-region";
        vm.AwsRegion = "";
        Assert.False(vm.TryConfirm());
        Assert.Equal("Region is required.", vm.AwsRegionError);

        vm.AwsProfile = "dev-sso";
        vm.AwsRegion = "";
        Assert.True(vm.TryConfirm(), vm.Error);

        vm.AwsProfile = "no-region";
        vm.AwsRegion = "";
        vm.AwsEndpointText = "http://127.0.0.1:8000";
        Assert.True(vm.TryConfirm(), vm.Error);
    }

    [Fact]
    public void Local_WithoutEndpoint_ReportsTheEndpoint_NotTheRegion()
    {
        var vm = NewDynamo();
        vm.AwsAuth = AwsAuthKind.Local;
        vm.AwsRegion = "";
        vm.AwsEndpointText = "";

        Assert.False(vm.TryConfirm());

        Assert.Null(vm.AwsRegionError);
        Assert.Equal("The local emulator needs an endpoint, e.g. http://127.0.0.1:8000.", vm.AwsEndpointError);
        Assert.Equal("The local emulator needs an endpoint, e.g. http://127.0.0.1:8000.", vm.Error);
    }

    [Fact]
    public void PickingAProfile_FillsAnEmptyRegion()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "dev-sso";
        Assert.Equal("eu-west-3", vm.AwsRegion);

        var typed = NewDynamo();
        typed.AwsRegion = "ap-south-1";
        typed.AwsProfile = "dev-sso";
        Assert.Equal("ap-south-1", typed.AwsRegion);
    }

    [Fact]
    public void RequiredFieldsPerSource()
    {
        var vm = NewDynamo();
        vm.AwsRegion = "eu-west-1";
        Assert.False(vm.TryConfirm());
        Assert.Equal("Choose an AWS profile.", vm.AwsProfileError);
        Assert.Null(vm.HostError);
        Assert.Null(vm.PortError);
        Assert.Null(vm.DatabaseError);

        vm.AwsAuth = AwsAuthKind.AccessKeys;
        Assert.False(vm.TryConfirm());
        Assert.Null(vm.AwsProfileError);
        Assert.Equal("Access key ID is required.", vm.UserError);
        Assert.Equal("Secret access key is required.", vm.AwsSecretError);

        vm.AwsAuth = AwsAuthKind.Local;
        Assert.False(vm.TryConfirm());
        Assert.Null(vm.UserError);
        Assert.Null(vm.AwsSecretError);
        Assert.Equal("The local emulator needs an endpoint, e.g. http://127.0.0.1:8000.", vm.AwsEndpointError);

        vm.AwsEndpointText = "localhost:8000";
        Assert.False(vm.TryConfirm());
        Assert.Equal(AwsEndpoint.FormatError, vm.AwsEndpointError);

        vm.AwsEndpointText = "http://127.0.0.1:8000";
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Null(vm.AwsEndpointError);
    }

    [Fact]
    public void Endpoint_IsNormalisedOnSave_WithTheNote()
    {
        var vm = NewDynamo();
        vm.AwsAuth = AwsAuthKind.Local;
        vm.AwsEndpointText = "http://localhost:8000";
        Assert.Equal(AwsEndpoint.LocalhostNote, vm.AwsEndpointNote);
        Assert.Null(vm.AwsEndpointWarning);
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Equal("http://127.0.0.1:8000", vm.Result!.Aws!.Endpoint);

        vm.AwsEndpointText = "http://10.0.0.5:8000";
        Assert.Null(vm.AwsEndpointNote);
        Assert.Equal(AwsEndpoint.PlainHttpWarning, vm.AwsEndpointWarning);
    }

    [Fact]
    public async Task AccessKeys_RoundTrip()
    {
        ConnectionConfig? tested = null;
        string? plain = null;
        var vm = Dialog(test: (c, p, _) =>
        {
            tested = c;
            plain = p;
            return Task.CompletedTask;
        });
        vm.Name = "orders";
        vm.Kind = DbKind.DynamoDb;
        vm.AwsRegion = "eu-west-1";
        vm.AwsAuth = AwsAuthKind.AccessKeys;
        vm.User = " AKIAEXAMPLE ";
        vm.Password = "secret";

        await vm.TestConnectionAsync();

        Assert.True(vm.TestSucceeded, vm.TestMessage);
        Assert.Equal(DbKind.DynamoDb, tested!.Kind);
        Assert.Equal("secret", plain);

        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Equal("AKIAEXAMPLE", vm.Result!.User);
        Assert.Equal("secret", _fx.Protector.Unprotect(vm.Result.ProtectedPassword!));
        Assert.Equal(AwsAuthKind.AccessKeys, vm.Result.Aws!.Auth);
        Assert.Null(vm.Result.Aws.Profile);

        // Editing it keeps the saved secret when none is typed.
        var edited = Dialog(vm.Result);
        Assert.True(edited.HasSavedPassword);
        Assert.True(edited.TryConfirm(), edited.Error);
        Assert.Equal(vm.Result.ProtectedPassword, edited.Result!.ProtectedPassword);
    }

    [Theory]
    [InlineData(DbKind.Postgres, AuthMode.Integrated)]
    [InlineData(DbKind.SqlServer, AuthMode.EntraInteractive)]
    public void AccessKeys_AfterARelationalModeWithoutPassword_SaveTheSecret(DbKind relational, AuthMode mode)
    {
        var vm = Dialog();
        vm.Name = "orders";
        vm.Kind = relational;
        vm.Auth = mode;
        vm.Kind = DbKind.DynamoDb;
        vm.AwsRegion = "eu-west-1";
        vm.AwsAuth = AwsAuthKind.AccessKeys;
        vm.User = "AKIAEXAMPLE";
        vm.Password = "secret";

        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.NotNull(vm.Result!.ProtectedPassword);
        Assert.Equal("secret", _fx.Protector.Unprotect(vm.Result.ProtectedPassword!));
        Assert.Equal(AuthMode.Password, vm.Result.Auth);
    }

    [Fact]
    public async Task ProfileAndLocal_StoreNoUserNorSecret()
    {
        string? plain = "untouched";
        var vm = Dialog(test: (_, p, _) =>
        {
            plain = p;
            return Task.CompletedTask;
        });
        vm.Name = "orders";
        vm.Kind = DbKind.DynamoDb;
        vm.AwsAuth = AwsAuthKind.AccessKeys;
        vm.User = "AKIAEXAMPLE";
        vm.Password = "secret";

        vm.AwsAuth = AwsAuthKind.Profile;
        vm.AwsProfile = "dev-sso";
        await vm.TestConnectionAsync();
        Assert.Null(plain);
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Null(vm.Result!.User);
        Assert.Null(vm.Result.ProtectedPassword);
        Assert.Equal("dev-sso", vm.Result.Aws!.Profile);

        vm.AwsAuth = AwsAuthKind.Local;
        vm.AwsEndpointText = "http://127.0.0.1:8000";
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Null(vm.Result!.User);
        Assert.Null(vm.Result.ProtectedPassword);
        Assert.Null(vm.Result.Aws!.Profile);
    }

    [Fact]
    public void Result_HoldsTheRegionInDatabase_AndNoHostPortSshTls()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "dev-sso";
        vm.AwsRegion = " eu-west-3 ";

        Assert.True(vm.TryConfirm(), vm.Error);
        var saved = vm.Result!;
        Assert.Equal(DbKind.DynamoDb, saved.Kind);
        Assert.Equal("eu-west-3", saved.Database);
        Assert.Null(saved.Host);
        Assert.Null(saved.Port);
        Assert.Null(saved.Ssh);
        Assert.Null(saved.Tls);
        Assert.False(saved.Encrypt);
        Assert.False(saved.TrustServerCertificate);
        Assert.Equal(AuthMode.Password, saved.Auth);
        Assert.True(saved.ReadOnly);
        Assert.Equal(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"), saved.Aws);
    }

    [Fact]
    public void Edit_KeepsRoleArn()
    {
        var existing = Dynamo(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso", null, "arn:aws:iam::123456789012:role/reader"));
        var vm = Dialog(existing);

        Assert.Equal("eu-west-3", vm.AwsRegion);
        Assert.Equal("dev-sso", vm.AwsProfile);
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Equal(existing.Aws, vm.Result!.Aws);
    }

    [Fact]
    public void Edit_KeepsAProfileTheFilesNoLongerHave()
    {
        var vm = Dialog(Dynamo(new AwsConfig("", AwsAuthKind.Profile, "gone")));

        Assert.Contains("gone", vm.AwsProfileNames);
        Assert.Equal("", vm.AwsRegion);
    }

    [Fact]
    public async Task TestFailure_ShowsTheStageMessage()
    {
        var vm = Dialog(test: (_, _, _) => Task.FromException(new ConnectionStageException(ConnectionStage.AwsCredentials,
            "Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry.")));
        vm.Name = "orders";
        vm.Kind = DbKind.DynamoDb;
        vm.AwsProfile = "dev-sso";

        await vm.TestConnectionAsync();

        Assert.False(vm.TestSucceeded);
        Assert.Contains("aws sso login --profile dev-sso", vm.TestMessage);
    }

    [Fact]
    public void RelationalDialog_DoesNotReadTheProfiles()
    {
        var read = false;
        var vm = new ConnectionDialogViewModel(_fx.Protector, [], [], awsProfiles: () =>
        {
            read = true;
            return Profiles;
        });
        _ = vm.AwsProfileNames;

        Assert.False(read);
        Assert.Empty(vm.AwsProfileNames);
    }

    [AvaloniaFact]
    public void KindRoundTrip_KeepsTheProfile()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "dev-sso";
        var dialog = new ConnectionDialog { DataContext = vm };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        var box = dialog.FindControl<ComboBox>("AwsProfileBox")!;
        Assert.Equal("dev-sso", box.SelectedItem);

        // Another kind hides the AWS section; coming back finds the profile chosen, in the vm and in the drop-down.
        vm.Kind = DbKind.Postgres;
        Dispatcher.UIThread.RunJobs();
        vm.Kind = DbKind.DynamoDb;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("dev-sso", vm.AwsProfile);
        Assert.Equal("dev-sso", box.SelectedItem);
        vm.SelectedAwsProfile = null;   // what a drop-down writes when its list is swapped
        Assert.Equal("dev-sso", vm.AwsProfile);
        dialog.Close();
    }

    [Fact]
    public void SecretCheckbox_TextFollowsTheKind()
    {
        var keys = Dynamo(new AwsConfig("eu-west-1", AwsAuthKind.AccessKeys), user: "AKIAEXAMPLE",
            protectedPassword: _fx.Protector.Protect("secret"));
        var vm = Dialog(keys);
        Assert.True(vm.HasSavedPassword);
        Assert.Equal("Remove the saved secret access key", vm.ClearSavedPasswordText);

        var relational = Dialog(TreeFixture.Conn("pg", database: "shop", kind: DbKind.Postgres) with
        {
            ProtectedPassword = _fx.Protector.Protect("pw"),
        });
        Assert.Equal("Remove the saved password", relational.ClearSavedPasswordText);
    }

    private const string RoleArnText = "arn:aws:iam::123456789012:role/reader";

    [Fact]
    public void RoleArn_IsVisibleForProfileAndKeys_NotForLocal()
    {
        var vm = NewDynamo();

        vm.AwsAuth = AwsAuthKind.Profile;
        Assert.True(vm.ShowAwsRole);
        vm.AwsAuth = AwsAuthKind.AccessKeys;
        Assert.True(vm.ShowAwsRole);
        vm.AwsAuth = AwsAuthKind.Local;
        Assert.False(vm.ShowAwsRole);
        Assert.False(Dialog().ShowAwsRole);   // relational kind
    }

    [Fact]
    public void RoleArn_InvalidText_BlocksSaveWithAnInlineMessage()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "dev-sso";
        vm.AwsRoleArn = " reader ";

        Assert.False(vm.TryConfirm());
        Assert.Equal(
            "The role ARN \"reader\" is not valid: expected arn:aws:iam::123456789012:role/name.", vm.AwsRoleArnError);
        Assert.True(vm.ShowAwsAdvanced);

        vm.AwsRoleArn = RoleArnText;
        Assert.Null(vm.AwsRoleArnError);
        Assert.True(vm.TryConfirm(), vm.Error);
    }

    [Fact]
    public void RoleArn_RoundTripsTrimmed_AndEmptyIsNull()
    {
        var vm = NewDynamo();
        vm.AwsProfile = "dev-sso";
        vm.AwsRoleArn = "  " + RoleArnText + " ";
        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Equal(RoleArnText, vm.Result!.Aws!.RoleArn);

        var again = Dialog(vm.Result);
        Assert.Equal(RoleArnText, again.AwsRoleArn);
        Assert.True(again.ShowAwsAdvanced);
        again.AwsRoleArn = "  ";
        Assert.True(again.TryConfirm(), again.Error);
        Assert.Null(again.Result!.Aws!.RoleArn);
    }

    [Fact]
    public void RoleArn_OfALocalConnection_IsNotSaved()
    {
        var vm = Dialog(Dynamo(new AwsConfig("", AwsAuthKind.AccessKeys, null, "http://127.0.0.1:4566", RoleArnText), user: "k",
            protectedPassword: _fx.Protector.Protect("s")));
        vm.AwsAuth = AwsAuthKind.Local;

        Assert.True(vm.TryConfirm(), vm.Error);
        Assert.Null(vm.Result!.Aws!.RoleArn);
    }

    [AvaloniaFact]
    public void RoleArnField_HasLabelAutomationNameAndLeavesTheTabOrderWhenHidden()
    {
        var vm = NewDynamo();
        vm.AwsAuth = AwsAuthKind.AccessKeys;
        vm.ShowAwsAdvanced = true;
        var dialog = new ConnectionDialog { DataContext = vm };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        var box = dialog.FindControl<TextBox>("AwsRoleArnBox")!;

        Assert.Equal("Role ARN", Avalonia.Automation.AutomationProperties.GetName(box));
        Assert.Equal("arn:aws:iam::123456789012:role/name", box.Watermark);
        Assert.True(box.IsEffectivelyVisible);

        vm.AwsAuth = AwsAuthKind.Local;
        Dispatcher.UIThread.RunJobs();
        Assert.False(box.IsEffectivelyVisible);
        dialog.Close();
    }
}
