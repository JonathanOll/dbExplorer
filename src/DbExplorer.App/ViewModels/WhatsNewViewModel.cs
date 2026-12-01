using DbExplorer.Core.Updates;

namespace DbExplorer.App.ViewModels;

/// <summary>One line of the What's new window: a sentence and the muted scope chip next to it.</summary>
public sealed record WhatsNewItem(string Text, string? Scope)
{
    public bool HasScope => !string.IsNullOrEmpty(Scope);
}

/// <summary>A titled list of entries of one kind (New, Fixed, Faster).</summary>
public sealed record WhatsNewGroup(string Title, IReadOnlyList<WhatsNewItem> Items);

/// <summary>
/// The content of the What's new window: the entries of the given releases grouped by kind, capped so a long absence stays
/// readable. UI-free; the releases are already filtered to the ones to show (<see cref="Changelog.Between"/>).
/// </summary>
public sealed class WhatsNewViewModel
{
    /// <summary>Entries shown before the rest collapses into an "N older changes" link.</summary>
    public const int MaxEntries = 40;

    private static readonly (string Kind, string Title)[] Kinds = [("feat", "New"), ("fix", "Fixed"), ("perf", "Faster")];

    /// <param name="releases">Newest first, as <see cref="Changelog"/> returns them.</param>
    /// <param name="repository">"owner/name" for the releases link, or null (no link).</param>
    /// <param name="from">The last version the user ran, for the header of a multi-version list.</param>
    public WhatsNewViewModel(IReadOnlyList<ChangelogRelease> releases, string? repository, string? from)
    {
        // Newest releases come first, so cutting the flat list keeps the most recent changes.
        var all = releases.SelectMany(r => r.Entries).ToList();
        var shown = all.Take(MaxEntries).ToList();
        OlderCount = all.Count - shown.Count;
        ShownCount = shown.Count;

        Groups = Kinds
            .Select(k => new WhatsNewGroup(k.Title, shown.Where(e => e.Kind == k.Kind).Select(e => new WhatsNewItem(e.Text, e.Scope)).ToList()))
            .Where(g => g.Items.Count > 0)
            .ToList();

        var repo = AppIdentity.NormalizeRepository(repository);
        ReleasesUrl = repo is null ? null : $"https://github.com/{repo}/releases";

        Header = BuildHeader(releases, from);
    }

    public string Header { get; }

    /// <summary>"3 changes": what the list holds, under the header.</summary>
    public string Subtitle => ShownCount == 1 ? "1 change" : $"{ShownCount} changes";

    public IReadOnlyList<WhatsNewGroup> Groups { get; }

    public bool HasEntries => ShownCount > 0;

    public int ShownCount { get; }

    public int OlderCount { get; }

    public bool HasOlder => OlderCount > 0;

    /// <summary>The "N older changes" line is a link when the releases page is known, plain dim text otherwise.</summary>
    public bool ShowOlderLink => HasOlder && ReleasesUrl is not null;

    public bool ShowOlderPlain => HasOlder && ReleasesUrl is null;

    public string OlderText => OlderCount == 1 ? "1 older change" : $"{OlderCount} older changes";

    /// <summary>The GitHub releases page where the older changes live; null when the repository is unknown.</summary>
    public string? ReleasesUrl { get; }

    private static string BuildHeader(IReadOnlyList<ChangelogRelease> releases, string? from)
    {
        if (releases.Count == 1) return $"What's new in {Display(releases[0].Version)}";
        return AppVersion.ParseOrNull(from) is { } v ? $"What's new since {v}" : "What's new";
    }

    private static string Display(string version) => AppVersion.ParseOrNull(version)?.ToString() ?? version;
}
