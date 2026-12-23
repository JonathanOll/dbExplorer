using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Claude.Assist;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>What the Claude Code integration needs from the application; the window layer provides it, tests fake it.</summary>
/// <param name="ServerExe">The exe Claude Code starts with <c>--mcp</c>.</param>
/// <param name="ConfigFile">Where the MCP configuration of "Open in Claude Code" is written.</param>
/// <param name="LibraryDir">The folder the terminal opens in when no scripts repository is set.</param>
/// <param name="FindClaude">The claude executable, or null when it is not installed.</param>
/// <param name="Start">Starts the terminal.</param>
/// <param name="Dialogs">Shows the plain messages.</param>
/// <param name="Listen">Starts answering the MCP server; disposing stops. Null result: another instance answers already.</param>
/// <param name="BringToFront">Raises the window (restored when minimised) above the others: a tab Claude opened is meant to be seen.</param>
/// <param name="Runner">Runs <c>claude -p</c> for the side panel; without it there is no panel.</param>
public sealed record ClaudeHooks(
    string ServerExe,
    string DataDir,
    string ConfigFile,
    string LibraryDir,
    ClaudeActivityLog Log,
    Func<string?> FindClaude,
    Action<ProcessStartInfo> Start,
    IDialogService Dialogs,
    Func<Func<ClaudeAppRequest, CancellationToken, Task<ClaudeAppReply>>, IDisposable?>? Listen = null,
    Action? BringToFront = null,
    IClaudeProcessRunner? Runner = null);

/// <summary>The Claude Code integration in the app: what the MCP server may ask of it, and "Open in Claude Code".</summary>
public partial class MainViewModel
{
    /// <summary>Tabs proposed by Claude that may be open at once: a runaway session must not bury the user's work.</summary>
    internal const int MaxProposedTabs = 20;

    internal const string ProposedHeader = "-- Proposed by Claude Code. Review it before running: nothing was executed.\n";

    private ClaudeHooks? _claude;
    private IDisposable? _claudeListener;
    private readonly HashSet<Guid> _proposedTabs = [];

    /// <summary>Only stores the hooks (nothing at start-up); <see cref="SyncClaudeListener"/> starts listening.</summary>
    public void UseClaude(ClaudeHooks hooks)
    {
        _claude = hooks;
        Assistant = hooks.Runner is not { } runner ? null : new ClaudeAssistant(() => Tree.Config, Tree.SetClaude, hooks.FindClaude,
            runner, Path.Combine(hooks.DataDir, "claude", "ask"), hooks.Log, Tree.Protector);
        // Tabs restored before this call keep working without it; the window wires Claude before restoring them.
    }

    /// <summary>The questions to Claude Code; null until <see cref="UseClaude"/> gives the means to run it.</summary>
    internal ClaudeAssistant? Assistant { get; private set; }

    /// <summary>Stops every question still waiting for an answer (the window is closing).</summary>
    public void StopClaudeQuestions()
    {
        foreach (var tab in Tabs.OfType<ScriptTabViewModel>()) tab.ClaudePanel?.Stop();
    }

    /// <summary>Listens for the MCP server while the integration is on, and only then.</summary>
    public void SyncClaudeListener()
    {
        foreach (var tab in Tabs.OfType<ScriptTabViewModel>()) tab.RefreshClaude();
        if (_claude?.Listen is not { } listen) return;
        if (!Tree.Config.Claude.Enabled)
        {
            _claudeListener?.Dispose();
            _claudeListener = null;
        }
        else
        {
            _claudeListener ??= listen(HandleOnUiThreadAsync);
        }
    }

    /// <summary>Runs a delegate on the UI thread; replaced by the window layer (tests run it in place).</summary>
    public Func<Func<ClaudeAppReply>, Task<ClaudeAppReply>> ClaudeDispatch { get; set; } = work => Task.FromResult(work());

    private Task<ClaudeAppReply> HandleOnUiThreadAsync(ClaudeAppRequest request, CancellationToken ct) =>
        ClaudeDispatch(() => HandleClaudeRequest(request));

    /// <summary>
    /// A request of the MCP server. Access is decided here again, from the settings in memory: what the other process says
    /// is not taken on trust.
    /// </summary>
    public ClaudeAppReply HandleClaudeRequest(ClaudeAppRequest request)
    {
        if (!Tree.Config.Claude.Enabled) return new ClaudeAppReply(false, ClaudePolicy.Disabled);
        return request.Op switch
        {
            ClaudeAppRequest.OpenScript => OpenProposedScript(request),
            ClaudeAppRequest.OpenActions => OpenProposedActions(request),
            ClaudeAppRequest.ActiveTab => ReadActiveTab(),
            _ => new ClaudeAppReply(false, "Unknown request."),
        };
    }

    private ClaudeAppReply OpenProposedScript(ClaudeAppRequest request)
    {
        var connection = Tree.Config.Connections.FirstOrDefault(c => c.Id == request.ConnectionId);
        if (connection is null) return new ClaudeAppReply(false, "This connection no longer exists.");
        if (ClaudePolicy.For(Tree.Config, connection) is { Allowed: false } refused) return new ClaudeAppReply(false, refused.Refusal);
        if (string.IsNullOrWhiteSpace(request.Sql) || request.Sql.Length > 100_000) return new ClaudeAppReply(false, "The SQL is empty or too long.");

        if (TooManyProposals() is { } full) return full;

        var title = Visible(request.Title ?? "", keepLines: false).Trim();
        if (title.Length > 60) title = title[..60];
        var tab = CreateScriptTab(connection, null);
        tab.NameProposal(title.Length == 0 ? "Claude" : "Claude: " + title);
        tab.Text = ProposedHeader + Visible(request.Sql, keepLines: true);
        _proposedTabs.Add(tab.Id);
        Tabs.Add(tab);
        // In front, and the window with it: the user asked for it to be seen. The tab only shows SQL (never run by itself).
        ActiveTab = tab;
        _claude?.BringToFront?.Invoke();
        Status.Info($"Claude Code opened a script tab on {connection.Name}. Nothing was executed.");
        return new ClaudeAppReply(true);
    }

    private ClaudeAppReply? TooManyProposals()
    {
        _proposedTabs.IntersectWith(Tabs.OfType<ScriptTabViewModel>().Select(t => t.Id)
            .Concat(Tabs.OfType<ActionTabViewModel>().Select(t => t.Id)));
        return _proposedTabs.Count < MaxProposedTabs ? null
            : new ClaudeAppReply(false, $"{MaxProposedTabs} proposed tabs are open already: the user has to close some.");
    }

    private ClaudeAppReply OpenProposedActions(ClaudeAppRequest request)
    {
        if (request.Actions is not { Count: > 0 and <= ActionSheetFile.MaxActions } actions)
            return new ClaudeAppReply(false, $"An action tab needs 1 to {ActionSheetFile.MaxActions} actions.");

        var cards = new List<ActionCard>();
        foreach (var action in actions)
        {
            var connection = Tree.Config.Connections.FirstOrDefault(c => c.Id == action.ConnectionId);
            if (connection is null) return new ClaudeAppReply(false, "This connection no longer exists.");
            if (ClaudePolicy.For(Tree.Config, connection) is { Allowed: false } refused) return new ClaudeAppReply(false, refused.Refusal);
            if (EngineCapabilities.For(connection.Kind).IsDocument)
                return new ClaudeAppReply(false, ClaudePolicy.CannotConnectUnattended(connection));
            if (string.IsNullOrWhiteSpace(action.Sql) || action.Sql.Length > 100_000)
                return new ClaudeAppReply(false, "The SQL of an action is empty or too long.");
            var label = Visible(action.Label ?? "", keepLines: false).Trim();
            if (label.Length is 0 or > 80) return new ClaudeAppReply(false, "An action needs a label of at most 80 characters.");
            var description = Visible(action.Description ?? "", keepLines: true).Trim();
            if (description.Length > 500) description = description[..500];
            if (action.Width is not null && TileWidths.Parse(action.Width) is null)
                return new ClaudeAppReply(false, "An action has an unknown width.");
            cards.Add(new ActionCard(label, description.Length == 0 ? null : description, connection.Id, connection.Name,
                Visible(action.Sql, keepLines: true)) { Width = TileWidths.Parse(action.Width) });
        }
        if (TooManyProposals() is { } full) return full;

        var title = Visible(request.Title ?? "", keepLines: false).Trim();
        if (title.Length > 60) title = title[..60];
        if (CreateActionTab(new ActionSheet(title, cards), fromClaude: true) is not { } tab)
            return new ClaudeAppReply(false, "These connections no longer exist.");
        _proposedTabs.Add(tab.Id);
        Tabs.Add(tab);
        ActiveTab = tab;
        _claude?.BringToFront?.Invoke();
        Status.Info($"Claude Code opened a tab of {cards.Count} action(s). Nothing was executed.");
        return new ClaudeAppReply(true);
    }

    /// <summary>What is shown is what would run: see <see cref="VisibleText.Clean"/>.</summary>
    internal static string Visible(string text, bool keepLines) => VisibleText.Clean(text, keepLines);

    private ClaudeAppReply ReadActiveTab()
    {
        // A document table is not offered to Claude Code yet; the reply names neither its connection nor its table.
        if (ActiveTab is DocumentTabViewModel { Connection: var document })
            return new ClaudeAppReply(false, $"The active tab is a {document.Kind.ShortName()} table: reading it is not available to Claude Code yet.");
        if (ActiveTab is not ScriptTabViewModel tab) return new ClaudeAppReply(false, "The active tab is not a script tab.");
        var connection = Tree.Config.Connections.FirstOrDefault(c => c.Id == tab.Connection.Id);
        if (connection is null) return new ClaudeAppReply(false, "The connection of the active tab no longer exists.");
        var grant = ClaudePolicy.For(Tree.Config, connection);
        if (!grant.Allowed) return new ClaudeAppReply(false, "The connection of the active tab is not allowed for Claude Code.");

        var (error, note) = tab.ErrorToShare;
        // An error message can quote values of the tables.
        if (error is not null && !grant.CanReadData)
            (error, note) = (null, "The last run failed. Its message is not shared: it may quote data, and this connection is schema only.");
        return new ClaudeAppReply(true, Tab: new ClaudeActiveTab(
            connection.Id, connection.Name, tab.Title.TrimStart('•', ' '), tab.Text, error, note));
    }

    // ---- Open in Claude Code ----

    [RelayCommand]
    private async Task OpenInClaudeCodeAsync()
    {
        if (_claude is not { } claude) return;
        try
        {
            if (!Tree.Config.Claude.Enabled)
            {
                if (await claude.Dialogs.ConfirmAsync(new ConfirmRequest("Open in Claude Code",
                        "The Claude Code integration is turned off.", "Open settings",
                        "Turn it on and choose the connections Claude Code may use, then try again.", DialogTone.Info)))
                    await OpenOptionsAsync("claude");
                return;
            }

            var repository = Tree.Config.DbUpdatePath;
            // Disk and PATH are read off the UI thread: the repository may be on a share.
            var (executable, folder) = await Task.Run(() => (claude.FindClaude(), ScriptsFolder(repository, claude.LibraryDir)));
            if (executable is null)
            {
                await claude.Dialogs.ConfirmAsync(new ConfirmRequest("Claude Code not found", ClaudeLauncher.NotInstalled, "OK",
                    Tone: DialogTone.Info));
                return;
            }

            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(claude.ConfigFile)!);
                File.WriteAllText(claude.ConfigFile, ClaudeLauncher.McpConfig(claude.ServerExe, claude.DataDir));
            });
            SyncClaudeListener();
            claude.Start(ClaudeLauncher.Terminal(executable, claude.ConfigFile, folder));
            Status.Info($"Claude Code is starting in {folder}.");
        }
        catch (Exception e)
        {
            Status.Error($"Cannot open Claude Code: {ErrorText.Describe(e)}");
        }
    }

    /// <summary>
    /// The scripts repository: the Git repository that holds the dbupdate folder (that folder without one). Without a
    /// dbupdate folder, the script library.
    /// </summary>
    internal static string ScriptsFolder(string? dbUpdatePath, string libraryDir)
    {
        if (!string.IsNullOrWhiteSpace(dbUpdatePath) && Directory.Exists(dbUpdatePath))
        {
            var folder = Path.GetFullPath(dbUpdatePath);
            for (var at = new DirectoryInfo(folder); at is not null; at = at.Parent)
                if (Path.Exists(Path.Combine(at.FullName, ".git"))) return at.FullName;
            return folder;
        }
        Directory.CreateDirectory(libraryDir);
        return libraryDir;
    }

    private ClaudeSettingsAccess? ClaudeSettingsAccess => _claude is not { } claude ? null : new(
        () => Tree.Config.Claude,
        () => Tree.Config.Connections.ToList(),
        settings =>
        {
            var saved = Tree.SetClaude(settings);
            SyncClaudeListener();
            return saved;
        },
        claude.Log,
        ClaudeLauncher.AddCommand(claude.ServerExe, claude.DataDir));
}
