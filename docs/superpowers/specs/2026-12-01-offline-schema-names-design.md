# Table and column names from the cache, without connecting (design, small change)

## Intent and why
In a script tab that is not connected (restored tabs, after a restart, after a disconnect), names are not resolved: no hover
card, no Ctrl+click / F12, completion offers keywords only. The user does not want to connect each time for these basic
functions. A persistent cache of the schema names already exists (`Core/Metadata/MetadataCache.cs`, written after every connect
and refresh) but only Quick Open reads it.

## Goals
- A script tab without an open session resolves table, view and column names from the cache: Ctrl+click / F12 (the click then
  connects on demand, as today, to open the data), underline while Ctrl is held, hover card (columns without types),
  completion of table and column names.
- Once the connection is open, the live schema replaces the cached one.

## Non-goals
- Types, nullability, keys, foreign keys, comments in the cache (names only). Join suggestions and detailed completion stay
  connection-only.
- Routines from the cache in the editor (already cached for Quick Open; out of scope for the editor here).
- Any use of the cache by the table editor, the Claude panel or the MCP server: they keep the live schema and the access policy.

## Anti-goals
- Reading the cache before first paint, or on the UI thread, or on every keystroke (load once per connection, memoise).
- Showing the tables of another database after a connection was repointed (hence the fingerprint).
- Letting a cached placeholder `TableInfo` reach a path that needs real types or keys (`TableTabViewModel` re-finds the live table).

## Constraints
- Repo rules in `CLAUDE.md`; the cache is not config, so the `ConfigStore.Load` copy rule does not apply.
- Any file read before the window is usable needs a source-generated JSON context; this read is lazy and off the start-up path,
  but a source-generated context is still preferred. `StartupJsonTests` guards `set` properties on startup types.
- Write order stays under the existing `_cacheGate`; temp file + move pattern kept.

## Approaches
1. **Wire the existing cache into script tabs (chosen by the user).** Add a target fingerprint and a format version to the
   cache file; script tabs read it lazily when no session is open. About 1 to 2 days.
2. Keep the schema in memory after a disconnect: lost at restart. Rejected.
3. Connect in the background when tabs are restored: breaks "no connection before first paint". Rejected.

## Design
- **Core:** `MetadataCache` file gets `version` and `fingerprint` (kind, host, port, database, user, auth, SSH host: no secrets;
  excludes name, folder, read-only, environment; reuse the `SessionManager.SameDatabase` logic). `Load` returns empty when the
  version is unknown or the fingerprint differs from the connection's. Old files (no fingerprint) load as empty until the next
  successful connect rewrites them. `Save` writes both. Source-generated context for the cache DTOs.
- **Core:** `CachedSchema.ToCompletionSchema(...)` builds an `ICompletionSchema` of placeholder `TableInfo` from the cached names
  (column type text empty, `ClrType` object, not nullable, no keys, no FKs, no comments), flagged so consumers know it is from
  the cache (`IsFromCache`).
- **App:** `ScriptTabViewModel.CompletionSchema`: open session wins; else a per-connection, memoised, async lazy load of the cache
  (off the UI thread, started on first access, raises the same "schema changed" notification the live load uses so completion
  and hover refresh), else null. On connect the memo is dropped and the live schema is used.
- **Messages:** `GoToDefinitionDisabledReason` / `DisabledReason` keep their wording for the truly-unknown case ("Connect to go
  to definitions: ..." only when there is no cache either). The hover card of a cached table says nothing about types. A
  Ctrl+click on a cached name connects (existing `ResolveSession`) then opens the table; if the table no longer exists after the
  connection, the existing "gone" path reports it.
- **Docs:** `docs/settings.md` (cache), `docs/limitations.md` (the cache can lag behind changes made elsewhere; refreshed at every
  connect).

## Tests
- Core: fingerprint match / mismatch / old file / unknown version / corrupt file; round trip of names; `ToCompletionSchema`.
- App (view model, real SQLite fixture): a tab with no session but a cache resolves a table, a view and a column, and
  Ctrl+click on it connects then opens the table; a connection repointed to another database ignores the old cache; after connect
  the live schema is used; the table editor never receives a cached `TableInfo`; no read happens at construction (restored tab).

## Left to the builder
Exact DTO shape and file naming (keep existing file names for compatibility where possible); the notification used to refresh
completion; wording of any tooltip that says a name comes from the cache.
