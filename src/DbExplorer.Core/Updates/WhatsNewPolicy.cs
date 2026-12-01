namespace DbExplorer.Core.Updates;

/// <summary>What the start-up wiring does about the "What's new" window.</summary>
public enum WhatsNewAction
{
    /// <summary>Show nothing and save nothing.</summary>
    Nothing,
    /// <summary>Show nothing, but save the current version as the last one seen (first run, downgrade).</summary>
    RecordOnly,
    /// <summary>Show the notes since <see cref="WhatsNewDecision.From"/>, and save the current version.</summary>
    Show,
}

/// <param name="From">The last version the user ran; set only for <see cref="WhatsNewAction.Show"/>.</param>
public readonly record struct WhatsNewDecision(WhatsNewAction Action, string? From);

/// <summary>Decides, from the version stored in the config and the running one, whether the window opens.</summary>
public static class WhatsNewPolicy
{
    public static WhatsNewDecision Decide(string? lastSeen, string current)
    {
        // Unknown (unstamped 1.0.0, unparsable) means a dev build: no notes, and no recording either, so a later
        // real build still compares against the last real version.
        var running = AppVersion.FromInformational(current);
        if (running is null) return new(WhatsNewAction.Nothing, null);

        // First run, or a stored value we cannot read: nothing to compare with, start from now.
        var seen = AppVersion.ParseOrNull(lastSeen);
        if (seen is null) return new(WhatsNewAction.RecordOnly, null);

        var c = seen.CompareTo(running);
        if (c == 0) return new(WhatsNewAction.Nothing, null);
        // A downgrade must not replay old notes; recording the lower version lets the next upgrade show again.
        if (c > 0) return new(WhatsNewAction.RecordOnly, null);
        return new(WhatsNewAction.Show, lastSeen);
    }
}
