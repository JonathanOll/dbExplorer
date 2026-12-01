# What's new window after an update (design)

## Intent and why
After the app updated itself, the user should see what changed. Releases are published on every push to `main` with an
empty body, there is no changelog file and no "what's new" UI, and the app does not remember which version it ran last.
The commit subjects (all Conventional Commits) are a good raw source if filtered and, when too technical, overridden.

## Goals
- At the first start after an update, a "What's new" window opens once and lists everything that changed between the last
  version the user ran and the current one (skipped versions included), grouped as New (`feat`), Fixed (`fix`),
  Faster (`perf`).
- Works offline and without any network call.
- A commit can carry a `Release-note:` trailer whose text replaces its subject in the changelog.
- Help menu entry "What's new" reopens the entries of the current version.

## Non-goals
- Showing notes before updating (in the update banner). Writing GitHub release bodies. Per-user language: English only.
- Editing the changelog by hand in the repo (the source is git history + trailers).

## Anti-goals
- Nothing heavy before first paint: the window opens after the main window is up, like the update check.
- Never shown on a first install, on a dev build (version 1.0.0 = unknown), on a downgrade, or twice for one update.
- A broken or missing changelog file must never block start-up or the window: it just shows nothing.

## Constraints
- Repo rules in `CLAUDE.md`. A new persisted setting goes in `AppConfig` **and** the explicit copy in `ConfigStore.Load`
  (`set`, not `init`). Core has no UI; dialogs go through `IDialogService` / `IUpgradeDialogs` so tests can fake them.
- Release pipeline is `.github/workflows/release.yml`: GitVersion, tags `v<SemVer>`, `dotnet publish`, zip. One release per
  push to `main`, so one release often holds one to a few commits.
- The version at runtime is `AppVersion.Current`; `1.0.0` means unknown.

## Approaches
1. **Changelog embedded in the app (chosen by the user).** CI generates `changelog.json` from tags and commits; the app
   embeds it and reads the entries between last-seen and current version. Offline, covers skipped versions, no rate limit.
2. Fetch GitHub releases at start: needs filled release bodies, a list call (60/h unauthenticated), fails offline. Rejected.
3. Only the latest release body: misses every skipped version. Rejected.

## Design
- **CI (`scripts/generate-changelog.ps1`, called from `release.yml` after the tag is created and before `dotnet publish`):**
  for every tag `v*` in order, collect commits `previousTag..tag` (merge commits skipped), keep types `feat|fix|perf`, take the
  `Release-note:` trailer if present else the subject, drop the `type(scope): ` prefix and capitalise. Output
  `src/DbExplorer.App/Updates/changelog.json`: `[{ "version": "1.0.48", "date": "...", "entries": [{ "kind": "feat", "scope":
  "editor", "text": "..." }] }]`, newest first. The file is generated, git-ignored, and embedded as a resource only when it
  exists (a dev build has none).
- **Core (`Updates/`):** `ChangelogEntry`, `ChangelogRelease` records; `Changelog.Parse(json)` tolerant (bad or empty input gives
  an empty list); `Changelog.Between(releases, from, to)` returns releases with `from < version <= to` (SemVer compare);
  `WhatsNewPolicy.Decide(lastSeen, current)` returns Show(from) / SetOnly / Nothing: null lastSeen = first run (SetOnly),
  current is `1.0.0` = Nothing, equal or lower = Nothing (lower also resets lastSeen), higher = Show.
- **Config:** `AppConfig.LastSeenVersion` (`string?`), copied in `ConfigStore.Load`; old files load with null.
- **App:** `WhatsNewViewModel` (grouped entries, cap of about 40 newest entries then a "N older changes" line linking to the
  GitHub releases page: builder's call on the exact cap), `WhatsNewDialog` opened through `IUpgradeDialogs` from the start-up
  wiring (`UpdateStartup` / `App.axaml.cs`), after first paint at background priority. `LastSeenVersion` is saved when the
  window opens (a crash must not loop it). One primary button "Close". Tokens only, light and dark, tooltip rules as in
  `docs/ui/README.md`.
- **Help menu and palette:** "What's new" (my call: cheap, and the window would otherwise be unreachable after a missed click)
  opens the same window with the current version's entries, or "No release notes for this build" when empty.
- **Docs:** `docs/install.md` (update flow) and `docs/features.md` get a short section; `CLAUDE.md` Workflow gets one line saying
  a user-facing sentence can go in a `Release-note:` trailer.

## Tests
- Core: `Changelog.Parse` (good, empty, garbage), `Between` (skipped versions, boundaries, SemVer ordering 1.0.9 vs 1.0.10),
  `WhatsNewPolicy` (first run, dev build, equal, downgrade, upgrade), `ConfigStore` round trip with and without the field.
- Script test (Core.Tests or a dry run in CI): the generator on a throwaway git repo with tags, a merge commit, a `docs:`
  commit and a `Release-note:` trailer.
- App: view model groups and caps entries; start-up wiring shows the dialog once (fake `IUpgradeDialogs`), not on first run.
- UiShots scene `whats-new`, light and dark, shots to `docs/ui/after/`.

## Decisions taken without the user (builder check)
- When `Show` is decided but the entries between last-seen and current are all empty (docs-only pushes are common), the window
  is **not** opened, but `LastSeenVersion` is still saved. The generator keeps releases with an empty `entries` array so the
  Help entry can tell "build known, nothing to say" from "no changelog in this build".
- Users who update from the first build that has this feature have a null `LastSeenVersion` and are treated as a first run:
  they see no notes for that one update. Accepted to keep `WhatsNewPolicy.Decide` simple.

## Left to the builder
PowerShell vs bash for the script (CI is Windows? check `release.yml`); JSON property names and source-generated context;
the window's layout inside the UI rules; exact cap; wording of group titles.
