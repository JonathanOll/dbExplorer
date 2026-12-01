using DbExplorer.Core.Updates;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// Decides when the What's new window opens and opens it: once after an update (start-up) and on demand (Help menu, palette).
/// UI-free: the window goes through <see cref="IUpgradeDialogs"/>, the notes come from a loader (the embedded changelog) and the
/// last-seen version is saved through a delegate, so all of it is testable. Nothing here may break start-up.
/// </summary>
public sealed class WhatsNewCoordinator(
    IUpgradeDialogs dialogs, Func<IReadOnlyList<ChangelogRelease>> loadReleases, string? repository, AppVersion? current)
{
    /// <summary>
    /// The start-up path, called after the first paint. Saves the last-seen version before showing the window, so a crash in
    /// it cannot make it come back at every start. Never throws.
    /// </summary>
    /// <param name="lastSeen">The persisted <c>LastSeenVersion</c> (null on a first run).</param>
    /// <param name="saveLastSeen">Persists the version the app now runs.</param>
    public async Task RunAtStartupAsync(string? lastSeen, Action<string> saveLastSeen)
    {
        try
        {
            // Unknown version (dev build): nothing to compare with, and nothing recorded either.
            if (current is null) return;
            var running = current.ToString();

            var decision = WhatsNewPolicy.Decide(lastSeen, running);
            if (decision.Action == WhatsNewAction.Nothing) return;
            if (decision.Action == WhatsNewAction.RecordOnly)
            {
                saveLastSeen(running);
                return;
            }

            // The file is small but it is still a read: keep it off the UI thread.
            var releases = await Task.Run(loadReleases);
            var unseen = Changelog.Between(releases, decision.From, running);
            saveLastSeen(running);
            // Docs-only pushes are common: a window with nothing in it would only be noise.
            if (!unseen.Any(r => r.Entries.Count > 0)) return;

            await dialogs.ShowWhatsNewAsync(new WhatsNewViewModel(unseen, repository, decision.From));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"What's new at start-up failed: {ex}");
        }
    }

    /// <summary>
    /// Opens the window with the running version's entries only. False (nothing opened) when this build has no changelog or the
    /// version has no entries: the caller says so in the status bar.
    /// </summary>
    public async Task<bool> ShowCurrentAsync()
    {
        if (current is null) return false;
        var releases = await Task.Run(loadReleases);
        var mine = releases.Where(r => current.Equals(AppVersion.ParseOrNull(r.Version))).ToList();
        if (!mine.Any(r => r.Entries.Count > 0)) return false;

        await dialogs.ShowWhatsNewAsync(new WhatsNewViewModel(mine, repository, from: null));
        return true;
    }
}
