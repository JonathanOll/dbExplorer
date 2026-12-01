using Avalonia.Threading;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Updates;

/// <summary>Builds the What's new coordinator and schedules its start-up check: never before the window is shown and idle.</summary>
internal static class WhatsNewStartup
{
    /// <param name="lastSeen">The persisted <c>LastSeenVersion</c>.</param>
    /// <param name="persistenceEnabled">False in read-only-config mode: the last-seen version could not be saved, so the window would come back at every start.</param>
    /// <param name="saveLastSeen">Persists the version the app now runs.</param>
    public static void Wire(MainWindow window, MainViewModel main, string? lastSeen, bool persistenceEnabled, Action<string> saveLastSeen)
    {
        // Cheap objects only: the changelog resource is read when the check or the menu entry runs.
        var coordinator = new WhatsNewCoordinator(
            new UpgradeDialogService(window), ChangelogSource.Load, AppIdentity.Current.Repository, AppVersion.Current);
        main.UseWhatsNew(coordinator);
        if (!persistenceEnabled) return;

        window.Opened += (_, _) => Dispatcher.UIThread.Post(
            () => _ = coordinator.RunAtStartupAsync(lastSeen, saveLastSeen), DispatcherPriority.Background);
    }
}
