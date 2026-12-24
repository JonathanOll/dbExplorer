using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Config;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App;

[SupportedOSPlatform("windows")] // DPAPI secret protector
public class App : Application
{
    public override void Initialize()
    {
        StartupTrace.Mark("platform-ready");
        AvaloniaXamlLoader.Load(this);
        Appearance.UiScaleHost.Install();   // every window wraps its content in the UI scale host
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            StartupTrace.Mark("app-xaml");
            // Config was read on a worker thread while Avalonia initialised (see StartupPrefetch).
            var prefetched = StartupPrefetch.Take(desktop.Args ?? []);
            var paths = prefetched.Paths;
            var status = new StatusModel();
            var protector = prefetched.Protector;
            var store = prefetched.Store;
            var startup = prefetched.Startup;
            if (startup.Notice is not null) status.Error(startup.Notice);

            // User settings come from the config that is already loaded: no extra IO. Applied before the window exists, so the first
            // paint already has the chosen theme, accent and scale; the default settings change nothing and cost nothing.
            var settings = Settings.SettingsService.Instance = new Settings.SettingsService(startup.Config.Settings);
            Appearance.AppearanceApplier.ResetTracking();
            if (settings.Current != new Core.Model.AppSettings()) Appearance.AppearanceApplier.Apply(settings.Current, this);
            settings.Changed += changed => Appearance.AppearanceApplier.Apply(changed, this);

            StartupTrace.Mark("config");
            var window = new MainWindow();
            StartupTrace.Mark("window-xaml");
            var dialogs = new DialogService(window);
            var cache = new MetadataCache(paths.CacheDir);
            var sessions = new SessionManager(store, cache, protector, hostKeyPrompt: new HostKeyDialog(window));
            var tree = new ConnectionTreeViewModel(
                store, startup.Config, sessions, status, dialogs, paths.DBeaverDir, startup.PersistenceEnabled);
            settings.Persist = tree.SetSettings;
            var main = new MainViewModel(tree, status, cache) { Banner = startup.Banner };
            var editDialogs = new EditDialogService(window);
            main.UseProductionDialogs(new ProductionDialogService(window));
            main.UseTableTabs(sessions, editDialogs);
            main.UseScriptTabs(new ScriptFiles(window), new Core.Scripting.ScriptSessionStore(paths.ScriptsDir), editDialogs);
            // The script library lives under the data folder; only its directory listing is read, when the tree is built.
            main.UseScriptLibrary(new Core.Scripting.ScriptLibrary(paths.LibraryDir), new Core.Scripting.RecentScripts(paths.RecentScriptsFile));
            // Before the tabs are restored: action files still among the scripts move here.
            main.UseTestSets(new Core.Scripting.ScriptLibrary(paths.TestSetsDir, Core.Scripting.ActionSheetFile.Extension));
            // Only stores the file path: the history is read when its window first opens.
            main.UseHistory(new Core.Scripting.QueryHistory(paths.HistoryFile), new HistoryDialogService(window), dialogs);
            tree.RevealInShell = ShellLauncher.Reveal;
            tree.OpenFolderInShell = ShellLauncher.OpenFolder;
            // Only stores the dialog service and the clipboard delegate: the dbupdate folder is not read until the gear menu opens.
            main.UseUpgrade(new UpgradeDialogService(window));
            main.UseExport(new ExportDialogService(window));
            main.CopyToClipboard = async text =>
            {
                if (window.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
            };
            tree.CopyText = main.CopyToClipboard;
            Claude.ClaudeStartup.Wire(window, main, paths, dialogs);
            // After the window is up: restoring the tabs (their editors, views) must not delay the first paint. Only tab shells
            // are built; nothing connects until a table tab is first selected (the active one loads at once).
            SessionStartup.Wire(window, main, startup, new Core.Config.TabSessionStore(paths.SessionFile),
                () => StartupPrefetch.TakeSession(prefetched));
            // The window persists the scripts and the tab session itself once its close is confirmed (MainWindow.OnClosed);
            // this covers an exit that does not go through the window (idempotent).
            desktop.Exit += (_, _) =>
            {
                main.PersistScripts();
                main.PersistSession();
                main.History?.Flush();   // history lines are written in the background: the last ones must not be lost
            };
            // The update check starts a few seconds after the window opened (see UpdateStartup); nothing here touches the disk. Not in
            // read-only-config mode: the real setting is unknown there.
            var launchArgs = desktop.Args ?? [];
            Updates.UpdateStartup.Wire(window, main, launchArgs, startup.Config.AutoUpdateCheck,
                AppPaths.UpdateCheckDisabled(launchArgs) || !startup.PersistenceEnabled, enabled => tree.SetAutoUpdateCheck(enabled));
            // The What's new window opens after the first paint, once per update (see WhatsNewStartup); a dev build or a first run shows nothing.
            Updates.WhatsNewStartup.Wire(window, main, startup.Config.LastSeenVersion, startup.PersistenceEnabled,
                version => tree.SetLastSeenVersion(version));
            window.RestorePlacement(paths.WindowStateFile);
            window.DataContext = main;
            StartupTrace.Mark("data-context");
            StartupTrace.Attach(window);
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}



