using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>Edits one connection. <see cref="Result"/> is set by <see cref="TryConfirm"/>.</summary>
public partial class ConnectionDialogViewModel : ObservableObject
{
    private readonly ISecretProtector _protector;
    private readonly IReadOnlyCollection<string> _takenNames;
    private readonly ConnectionConfig? _existing;
    private CancellationTokenSource? _testCts;

    // Which inline messages are due: after the first OK / Test they follow the input; a name clash always shows at once.
    private bool _showNameErrors;
    private bool _showConnectionErrors;

    private readonly Func<ConnectionConfig, string?, CancellationToken, Task> _test;

    /// <param name="test">Opens a throw-away connection (the session manager's, which knows SSH tunnels); direct by default.</param>
    /// <param name="awsProfiles">Lists the AWS profiles, read once the first time the kind is a document kind; the AWS files by default.</param>
    public ConnectionDialogViewModel(
        ISecretProtector protector, IReadOnlyList<string> folders, IReadOnlyCollection<string> takenNames,
        ConnectionConfig? existing = null, Func<ConnectionConfig, string?, CancellationToken, Task>? test = null,
        Func<IReadOnlyList<AwsProfileInfo>>? awsProfiles = null)
    {
        _test = test ?? SessionManager.TestConnectionAsync;
        _protector = protector;
        _takenNames = takenNames;
        _existing = existing;
        _awsProfiles = awsProfiles ?? (() => AwsProfileFiles.Read());
        // No edit across families: saved table tabs would come back on a document connection, and AWS settings would be lost.
        Kinds = existing is null
            ? AllKinds
            : [.. AllKinds.Where(k => EngineCapabilities.For(k).Family == EngineCapabilities.For(existing.Kind).Family)];
        // "None", like the environment; a folder that is itself named "None" keeps the old wording so it stays choosable.
        NoFolderLabel = folders.Contains("None", StringComparer.OrdinalIgnoreCase) ? "(no folder)" : "None";
        FolderChoices = [NoFolderLabel, .. folders];
        if (existing is null) return;

        Name = existing.Name;
        Kind = existing.Kind;
        Host = existing.Host ?? "";
        PortText = existing.Port?.ToString() ?? "";
        Database = existing.Database;
        User = existing.User ?? "";
        Folder = existing.Folder;
        Encrypt = existing.Encrypt;
        TrustServerCertificate = existing.TrustServerCertificate;
        ReadOnly = existing.ReadOnly;
        SelectedEnvironment = existing.Environment;
        Auth = existing.Auth;
        Encrypt = existing.Encrypt;   // choosing the mode above may have ticked it: the saved value wins
        LoadSsh(existing.Ssh);
        LoadTls(existing.Tls);
        LoadAws(existing.Aws);
    }

    private static readonly DbKind[] AllKinds = [DbKind.Postgres, DbKind.SqlServer, DbKind.MySql, DbKind.Sqlite, DbKind.DynamoDb];

    /// <summary>The engine cards: all kinds for a new connection, only those of the same family for an edit.</summary>
    public IReadOnlyList<DbKind> Kinds { get; }

    /// <summary>What the chosen engine offers; the form branches on it, never on a kind.</summary>
    public EngineCapabilities Capabilities => EngineCapabilities.For(Kind);

    /// <summary>The empty choice of the folder drop-down (the connection sits at the root of the tree).</summary>
    public string NoFolderLabel { get; }

    /// <summary>Entries of the folder drop-down: <see cref="NoFolderLabel"/> followed by the folder names.</summary>
    public IReadOnlyList<string> FolderChoices { get; }

    /// <summary>Bridge between the drop-down (which cannot select null) and <see cref="Folder"/> (null = tree root).</summary>
    public string SelectedFolderChoice
    {
        get => Folder ?? NoFolderLabel;
        set => Folder = value == NoFolderLabel ? null : value;
    }

    public IReadOnlyList<DbEnvironment> Environments => DbEnvironments.All;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowProductionHint))] private DbEnvironment _selectedEnvironment;

    public bool IsEdit => _existing is not null;
    public string Title => IsEdit ? "Edit connection" : "New connection";

    /// <summary>The primary button: a verb rather than "OK".</summary>
    public string OkText => IsEdit ? "Save" : "Add connection";

    /// <summary>The connection has a saved password that stays unless a new one is typed (or its removal is ticked).</summary>
    public bool HasSavedPassword =>
        !string.IsNullOrEmpty(_existing?.ProtectedPassword)
        && (IsDocument ? AwsAuth == AwsAuthKind.AccessKeys : SameSecretKind(_existing!.Auth, Auth));

    public string PasswordHint =>
        HasSavedPassword && !ClearSavedPassword ? "Saved. Type to replace it"
        : IsDocument ? ""   // a secret access key is required
        : "Optional";

    [ObservableProperty] private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSqlite), nameof(IsNetwork), nameof(IsSqlServer), nameof(DatabaseLabel), nameof(DatabasePlaceholder), nameof(ShowSsh), nameof(IsPostgres), nameof(ShowTls), nameof(PortWatermark), nameof(Capabilities), nameof(IsDocument), nameof(ShowDatabase))]
    private DbKind _kind = DbKind.Postgres;

    [ObservableProperty] private string _host = "";
    [ObservableProperty] private string _portText = "5432";
    [ObservableProperty] private string _database = "";
    [ObservableProperty] private string _user = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordHint))]
    private string _password = "";

    /// <summary>Remove the saved password on save (offered only when there is one and nothing new is typed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordHint))]
    private bool _clearSavedPassword;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFolderChoice))]
    private string? _folder;
    [ObservableProperty] private bool _encrypt;
    [ObservableProperty] private bool _trustServerCertificate;
    [ObservableProperty] private bool _readOnly;

    // On a new connection Read-only follows the engine's default until the user ticks or unticks it.
    private bool _readOnlyTouched;
    private bool _followingReadOnly;

    /// <summary>The first problem found by <see cref="TryConfirm"/>, or a failure that belongs to no field (the file picker).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeneralError))]
    private string? _error;

    // One inline message per field (null = fine), shown under the field.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _nameError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _hostError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _portError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGeneralError))] private string? _databaseError;

    /// <summary>An error that no field line explains (the banner shows it).</summary>
    public bool HasGeneralError =>
        Error is not null && NameError is null && !HasConnectionFieldError;

    private bool HasConnectionFieldError =>
        HostError is not null || PortError is not null || DatabaseError is not null || UserError is not null || AuthError is not null
        || SshHostError is not null || SshPortError is not null || SshUserError is not null || SshKeyError is not null
        || TlsCertificateError is not null
        || AwsRegionError is not null || AwsProfileError is not null || AwsEndpointError is not null || AwsSecretError is not null
        || AwsRoleArnError is not null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestTip))] private bool _isTesting;
    [ObservableProperty] private bool _testSucceeded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestMessage))]
    private string? _testMessage;

    public bool HasTestMessage => !string.IsNullOrEmpty(TestMessage);

    public ConnectionConfig? Result { get; private set; }

    public bool IsSqlite => Kind == DbKind.Sqlite;
    public bool IsNetwork => Capabilities.HasNetworkEndpoint;

    /// <summary>The database (or file) row; a document connection stores its region there instead.</summary>
    public bool ShowDatabase => !IsDocument;
    public bool IsSqlServer => Kind == DbKind.SqlServer;
    public string DatabaseLabel => IsSqlite ? "Data_base file" : "_Database";
    public string DatabasePlaceholder => IsSqlite ? @"C:\data\my.db" : "";

    /// <summary>The default port of the engine, shown in an empty port box (an empty port uses it).</summary>
    public string PortWatermark => EngineCapabilities.For(Kind).DefaultPort?.ToString() ?? "";

    /// <summary>The default SSH port, shown in an empty SSH port box.</summary>
    public string SshPortWatermark => SshTunnelConfig.DefaultPort.ToString();

    /// <summary>The "every write asks first" note is about Production only.</summary>
    public bool ShowProductionHint => SelectedEnvironment == DbEnvironment.Production;

    /// <summary>The tooltip of Test connection: what it does, or why it is off (a test is already running).</summary>
    public string TestTip => IsTesting ? "A test is running: wait for it, or cancel it." : "Try to connect with these settings";

    partial void OnKindChanging(DbKind oldValue, DbKind newValue)
    {
        // Follow the default port of the kind unless the user typed a custom one.
        var oldDefault = EngineCapabilities.For(oldValue).DefaultPort?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(PortText) || PortText == oldDefault)
            PortText = EngineCapabilities.For(newValue).DefaultPort?.ToString() ?? "";
    }

    partial void OnKindChanged(DbKind value)
    {
        FollowKindWithAuth();
        FollowKindWithTls();
        FollowKindWithAws();
        FollowKindWithReadOnly();
        ResetTest();
        RefreshErrors();
    }

    private void FollowKindWithReadOnly()
    {
        if (IsEdit || _readOnlyTouched) return;   // an edit keeps what was saved
        _followingReadOnly = true;
        try { ReadOnly = Capabilities.ReadOnlyByDefault; }
        finally { _followingReadOnly = false; }
    }

    partial void OnReadOnlyChanged(bool value)
    {
        if (!_followingReadOnly) _readOnlyTouched = true;
    }

    partial void OnNameChanged(string value) => RefreshErrors();
    partial void OnHostChanged(string value) { ResetTest(); RefreshErrors(); }
    partial void OnPortTextChanged(string value) { ResetTest(); RefreshErrors(); }
    partial void OnDatabaseChanged(string value) { ResetTest(); RefreshErrors(); }
    partial void OnUserChanged(string value) { ResetTest(); RefreshErrors(); }
    partial void OnPasswordChanged(string value) => ResetTest();
    partial void OnClearSavedPasswordChanged(bool value) => ResetTest();
    partial void OnTrustServerCertificateChanged(bool value) => ResetTest();

    partial void OnEncryptChanged(bool value)
    {
        ResetTest();
        if (!value) TrustServerCertificate = false;   // trusting a certificate means nothing without encryption
    }

    /// <summary>A test result must not stay on screen once the settings it described changed.</summary>
    private void ResetTest()
    {
        if (IsTesting) return;
        TestMessage = null;
        TestSucceeded = false;
    }

    private string? NameProblem(bool includeEmpty)
    {
        var name = Name.Trim();
        if (name.Length == 0) return includeEmpty ? "Name is required." : null;
        return _takenNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ? $"A connection named '{name}' already exists."
            : null;
    }

    private string? HostProblem() => IsNetwork && string.IsNullOrWhiteSpace(Host) ? "Host is required." : null;

    private string? DatabaseProblem() =>
        ShowDatabase && string.IsNullOrWhiteSpace(Database) ? (IsSqlite ? "Database file is required." : "Database is required.") : null;

    private string? PortProblem() =>
        IsNetwork && !string.IsNullOrWhiteSpace(PortText) && !(int.TryParse(PortText, out var port) && port is > 0 and <= 65535)
            ? "Port must be a number between 1 and 65535."
            : null;

    /// <summary>Recomputes the inline messages that are due.</summary>
    private void RefreshErrors()
    {
        NameError = NameProblem(includeEmpty: _showNameErrors);
        HostError = _showConnectionErrors ? HostProblem() : null;
        DatabaseError = _showConnectionErrors ? DatabaseProblem() : null;
        PortError = _showConnectionErrors ? PortProblem() : null;
        UserError = _showConnectionErrors ? UserProblem() : null;
        AuthError = _showConnectionErrors ? AuthProblem() : null;
        SshHostError = _showConnectionErrors ? SshHostProblem() : null;
        SshPortError = _showConnectionErrors ? SshPortProblem() : null;
        SshUserError = _showConnectionErrors ? SshUserProblem() : null;
        SshKeyError = _showConnectionErrors ? SshKeyProblem() : null;
        TlsCertificateError = _showConnectionErrors ? TlsCertificateProblem() : null;
        AwsRegionError = _showConnectionErrors ? AwsRegionProblem() : null;
        AwsProfileError = _showConnectionErrors ? AwsProfileProblem() : null;
        AwsSecretError = _showConnectionErrors ? AwsSecretProblem() : null;
        AwsEndpointError = _showConnectionErrors ? AwsEndpointProblem() : null;
        AwsRoleArnError = _showConnectionErrors ? AwsRoleArnProblem() : null;
        if (AwsRoleArnError is not null || AwsEndpointError is not null) ShowAwsAdvanced = true;   // the error must be visible
        if (Error is not null && NameError is null && !HasConnectionFieldError) Error = null;
    }

    /// <summary>Returns the first problem with the current input, or null when it is valid.</summary>
    public string? Validate() => NameProblem(includeEmpty: true) ?? ConnectionProblem();

    private string? ConnectionProblem() =>
        IsDocument ? DocumentProblem() :
        HostProblem() ?? PortProblem() ?? DatabaseProblem() ?? AuthProblem() ?? UserProblem() ?? TlsCertificateProblem()
        ?? SshHostProblem() ?? SshPortProblem() ?? SshUserProblem() ?? SshKeyProblem();

    public bool TryConfirm()
    {
        _showNameErrors = _showConnectionErrors = true;
        RefreshErrors();
        Error = Validate();
        if (Error is not null) return false;
        Result = BuildConfig(ProtectedPasswordForSave());
        return true;
    }

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        // A test needs the connection fields only: the name (and a clash with another connection) is not its business.
        _showConnectionErrors = true;
        RefreshErrors();
        if (ConnectionProblem() is not null)
        {
            TestSucceeded = false;
            TestMessage = null;   // the field lines say what to fix
            return;
        }

        var plain = IsDocument ? (ShowAwsKeys ? (Password.Length > 0 ? Password : ClearSavedPassword ? null : ExistingPlainPassword()) : null)
            : !AuthModes.UsesPassword(Auth) ? null
            : Password.Length > 0 ? Password : ClearSavedPassword ? null : ExistingPlainPassword();
        _testCts?.Dispose();
        _testCts = new CancellationTokenSource();
        IsTesting = true;
        TestMessage = !IsDocument && Auth == AuthMode.EntraInteractive
            ? "Testing connection… Complete the sign-in in the window that opens."
            : "Testing connection…";
        TestSucceeded = false;
        var watch = Stopwatch.StartNew();
        try
        {
            var config = BuildConfig(null);
            await _test(config, plain, _testCts.Token);
            TestSucceeded = true;
            var route = config.Ssh is null ? "" : " through the SSH tunnel";
            TestMessage = $"Connection succeeded{route} in {watch.ElapsedMilliseconds} ms.";
        }
        catch (OperationCanceledException)
        {
            TestMessage = "Test cancelled.";
        }
        catch (Exception e)
        {
            TestMessage = ErrorText.Describe(e);
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void CancelTest() => _testCts?.Cancel();

    private string? ExistingPlainPassword()
    {
        if (!HasSavedPassword) return null;
        try
        {
            return _protector.Unprotect(_existing!.ProtectedPassword!);
        }
        catch (Exception)
        {
            return null; // undecryptable (other Windows user): the test then fails with the server's own message
        }
    }

    private string? ProtectedPasswordForSave()
    {
        if (IsDocument)
        {
            // A profile or an emulator keeps no secret, even one typed before. The relational Auth is stale here: ignore it.
            if (!ShowAwsKeys) return null;
        }
        else if (IsSqlite || !AuthModes.UsesPassword(Auth))
        {
            return null;
        }
        if (Password.Length > 0) return _protector.Protect(Password);
        return ClearSavedPassword || !HasSavedPassword ? null : _existing?.ProtectedPassword;
    }

    private ConnectionConfig BuildConfig(string? protectedPassword)
    {
        if (IsDocument) return BuildDocumentConfig(protectedPassword);
        var network = IsNetwork;
        return new ConnectionConfig(
            _existing?.Id ?? Guid.NewGuid(),
            Name.Trim(),
            Kind,
            string.IsNullOrWhiteSpace(Folder) ? null : Folder,
            network ? Host.Trim() : null,
            network && int.TryParse(PortText, out var port) ? port : null,
            Database.Trim(),
            ShowUser && !string.IsNullOrWhiteSpace(User) ? User.Trim() : null,
            protectedPassword,
            Encrypt: IsSqlServer && Encrypt,
            TrustServerCertificate: IsSqlServer && TrustServerCertificate,
            ReadOnly)
        {
            Environment = SelectedEnvironment,
            Auth = network ? Auth : AuthMode.Password,
            Ssh = BuildSsh(),
            Tls = BuildTls(),
        };
    }
}
