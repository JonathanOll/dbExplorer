using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>An entry of the AWS credentials drop-down.</summary>
public sealed record AwsAuthOption(AwsAuthKind Kind, string Label, string Hint);

// The AWS settings of a document connection (Amazon DynamoDB): region, credentials source and an optional endpoint.
public partial class ConnectionDialogViewModel
{
    private const string LocalNeedsEndpoint = "The local emulator needs an endpoint, e.g. http://127.0.0.1:8000.";

    private static readonly AwsAuthOption[] AwsAuthChoices =
    [
        new(AwsAuthKind.Profile, "AWS profile", "A profile of your AWS config files (aws configure, aws sso login)."),
        new(AwsAuthKind.AccessKeys, "Access keys", "An access key ID and its secret, stored encrypted for your Windows account."),
        new(AwsAuthKind.Local, "Local emulator", "DynamoDB Local or LocalStack: dummy credentials, the endpoint is required."),
    ];

    private Func<IReadOnlyList<AwsProfileInfo>> _awsProfiles = () => [];

    // Read once, the first time the kind is a document kind: a relational dialog never touches the AWS files.
    private IReadOnlyList<AwsProfileInfo>? _awsProfileList;

    public bool IsDocument => Capabilities.IsDocument;

    public IReadOnlyList<string> AwsRegionChoices => AwsRegions.All;

    [ObservableProperty] private string _awsRegion = "";

    public IReadOnlyList<AwsAuthOption> AwsAuthOptions => AwsAuthChoices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedAwsAuthOption), nameof(AwsAuthHint), nameof(ShowAwsProfile), nameof(ShowAwsKeys),
        nameof(ShowUser), nameof(ShowPassword), nameof(UserLabel), nameof(UserPlaceholder), nameof(PasswordLabel),
        nameof(HasSavedPassword), nameof(PasswordHint), nameof(ShowAwsRole))]
    private AwsAuthKind _awsAuth = AwsAuthKind.Profile;

    /// <summary>Bridge between the drop-down and <see cref="AwsAuth"/>; the null a list swap selects is ignored.</summary>
    public AwsAuthOption? SelectedAwsAuthOption
    {
        get => AwsAuthChoices.FirstOrDefault(o => o.Kind == AwsAuth);
        set { if (value is not null) AwsAuth = value.Kind; }
    }

    public string AwsAuthHint => SelectedAwsAuthOption?.Hint ?? "";

    /// <summary>The profile names of the AWS files, plus the saved one when the files no longer have it.</summary>
    public IReadOnlyList<string> AwsProfileNames
    {
        get
        {
            // A relational kind never reads the AWS files. Once they were read, the list stays: emptying it would make the
            // profile drop-down drop its selection, and the binding does not put back a value that did not change.
            if (!IsDocument && _awsProfileList is null) return [];
            var names = AwsProfileList().Select(p => p.Name).ToList();
            if (_existing?.Aws?.Profile is { Length: > 0 } saved && !names.Contains(saved)) names.Add(saved);
            return names;
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedAwsProfile))] private string? _awsProfile;

    /// <summary>
    /// Bridge between the profile drop-down and <see cref="AwsProfile"/>: another kind empties the list and the combo then
    /// selects null, which must not forget the profile when the user comes back to DynamoDB.
    /// </summary>
    public string? SelectedAwsProfile
    {
        get => AwsProfile;
        set { if (value is not null) AwsProfile = value; }
    }

    /// <summary>The checkbox under the secret field, named after the secret it removes.</summary>
    public string ClearSavedPasswordText => IsDocument ? "Remove the saved secret access key" : "Remove the saved password";

    /// <summary>The custom endpoint as typed; named so it does not hide the <see cref="Core.Documents.AwsEndpoint"/> class.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AwsEndpointNote), nameof(AwsEndpointWarning))]
    private string _awsEndpointText = "";

    public string? AwsEndpointNote => Core.Documents.AwsEndpoint.Check(AwsEndpointText).Note;
    public string? AwsEndpointWarning => Core.Documents.AwsEndpoint.Check(AwsEndpointText).Warning;

    public bool ShowAwsProfile => IsDocument && AwsAuth == AwsAuthKind.Profile;
    public bool ShowAwsKeys => IsDocument && AwsAuth == AwsAuthKind.AccessKeys;

    /// <summary>The role to assume with the credentials above, as typed; empty: use them directly.</summary>
    [ObservableProperty] private string _awsRoleArn = "";

    /// <summary>The Role ARN field: any source that has real credentials to assume it with (not an emulator).</summary>
    public bool ShowAwsRole => IsDocument && AwsAuth != AwsAuthKind.Local;

    /// <summary>The "Advanced" fold (endpoint, role) is open; it opens by itself for a local emulator or a saved endpoint.</summary>
    [ObservableProperty] private bool _showAwsAdvanced;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _awsRegionError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _awsProfileError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _awsEndpointError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _awsSecretError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _awsRoleArnError;

    private IReadOnlyList<AwsProfileInfo> AwsProfileList() => _awsProfileList ??= _awsProfiles();

    private void LoadAws(AwsConfig? aws)
    {
        if (aws is null) return;
        // The profile first: picking it fills an empty region, and a saved empty region must stay empty.
        AwsAuth = aws.Auth;
        AwsProfile = aws.Profile;
        AwsRegion = aws.Region;
        AwsEndpointText = aws.Endpoint ?? "";
        AwsRoleArn = aws.RoleArn ?? "";
        ShowAwsAdvanced = aws.Auth == AwsAuthKind.Local || !string.IsNullOrEmpty(aws.Endpoint) || !string.IsNullOrWhiteSpace(aws.RoleArn);
    }

    private void FollowKindWithAws()
    {
        OnPropertyChanged(nameof(AwsProfileNames));
        OnPropertyChanged(nameof(SelectedAwsProfile));   // after the list: the combo finds the kept profile in it again
        OnPropertyChanged(nameof(ClearSavedPasswordText));
        OnPropertyChanged(nameof(ShowAwsProfile));
        OnPropertyChanged(nameof(ShowAwsKeys));
        OnPropertyChanged(nameof(ShowAwsRole));
        OnPropertyChanged(nameof(UserLabel));
        OnPropertyChanged(nameof(UserPlaceholder));
        OnPropertyChanged(nameof(PasswordLabel));
        OnPropertyChanged(nameof(PasswordHint));
    }

    partial void OnAwsRegionChanged(string value) { ResetTest(); RefreshErrors(); }

    partial void OnAwsAuthChanged(AwsAuthKind value)
    {
        if (value == AwsAuthKind.Local) ShowAwsAdvanced = true;
        ResetTest();
        RefreshErrors();
    }

    partial void OnAwsProfileChanged(string? value)
    {
        if (IsDocument && string.IsNullOrWhiteSpace(AwsRegion) && AwsProfileList().FirstOrDefault(p => p.Name == value)?.Region is { } region)
            AwsRegion = region;
        ResetTest();
        RefreshErrors();
    }

    partial void OnAwsEndpointTextChanged(string value) { ResetTest(); RefreshErrors(); }

    partial void OnAwsRoleArnChanged(string value) { ResetTest(); RefreshErrors(); }

    private string? AwsRoleArnProblem() =>
        ShowAwsRole && !string.IsNullOrWhiteSpace(AwsRoleArn) && !AwsArn.TryParseRole(AwsRoleArn, out _)
            ? AwsArn.InvalidMessage(AwsRoleArn)
            : null;

    private string? AwsRegionProblem()
    {
        if (!IsDocument || !string.IsNullOrWhiteSpace(AwsRegion) || !string.IsNullOrWhiteSpace(AwsEndpointText)) return null;
        // A local emulator signs with the emulator default region: only its endpoint can be missing.
        if (AwsAuth == AwsAuthKind.Local) return null;
        // A profile that names its own region needs none here.
        var profileRegion = AwsAuth == AwsAuthKind.Profile
            ? AwsProfileList().FirstOrDefault(p => p.Name == AwsProfile)?.Region
            : null;
        return string.IsNullOrEmpty(profileRegion) ? "Region is required." : null;
    }

    private string? AwsProfileProblem() =>
        ShowAwsProfile && string.IsNullOrWhiteSpace(AwsProfile) ? "Choose an AWS profile." : null;

    private string? AwsSecretProblem() =>
        ShowAwsKeys && Password.Length == 0 && (ClearSavedPassword || !HasSavedPassword) ? "Secret access key is required." : null;

    private string? AwsEndpointProblem()
    {
        if (!IsDocument) return null;
        if (AwsAuth == AwsAuthKind.Local && string.IsNullOrWhiteSpace(AwsEndpointText)) return LocalNeedsEndpoint;
        return Core.Documents.AwsEndpoint.Check(AwsEndpointText).Error;
    }

    private string? DocumentProblem() =>
        AwsRegionProblem() ?? AwsProfileProblem() ?? UserProblem() ?? AwsSecretProblem() ?? AwsEndpointProblem() ?? AwsRoleArnProblem();

    private ConnectionConfig BuildDocumentConfig(string? protectedPassword)
    {
        var region = AwsRegion.Trim();
        var keys = AwsAuth == AwsAuthKind.AccessKeys;
        return new ConnectionConfig(
            _existing?.Id ?? Guid.NewGuid(),
            Name.Trim(),
            Kind,
            string.IsNullOrWhiteSpace(Folder) ? null : Folder,
            Host: null,
            Port: null,
            Database: region,
            User: keys && !string.IsNullOrWhiteSpace(User) ? User.Trim() : null,
            ProtectedPassword: keys ? protectedPassword : null,
            Encrypt: false,
            TrustServerCertificate: false,
            ReadOnly)
        {
            Environment = SelectedEnvironment,
            Auth = AuthMode.Password,
            Aws = new AwsConfig(
                region,
                AwsAuth,
                AwsAuth == AwsAuthKind.Profile ? AwsProfile : null,
                Core.Documents.AwsEndpoint.Check(AwsEndpointText).Url,
                ShowAwsRole && !string.IsNullOrWhiteSpace(AwsRoleArn) ? AwsRoleArn.Trim() : null),
        };
    }
}
