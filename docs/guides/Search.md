---
name: search
description: Local index search.
genre: reference
mode: DocumentMode
status: live
---

# Local index search

The index stores names, paths, logical file sizes and modification times from explicitly selected
roots. It is a point-in-time view. It does not start a watcher or infer ownership.
Keep the index private because paths can disclose local information.
See the [coverage specification](../specifications/CoverageSpecification.md) for the target
whole-namespace contract and the limits of the current selected scope.

## Import a legacy index

New indexes use SQLite regardless of the filename extension. Strata recognizes
existing indexes by content. Legacy JSON remains readable. To update an older
index, import it into a new file first.

```powershell
dotnet run --project src/Strata.Cli -- index import "index.json" "index.sqlite"
```

Import validates the snapshot, applies journal retention and leaves the input
untouched. It refuses to overwrite a destination. It never opens indexed paths
and cannot add metadata that the old snapshot lacks. The catalog, history,
event batches and directory review still use their own JSON formats.

## Build and refresh

Use these fictional paths only with disposable data in an isolated environment.

```powershell
dotnet run --project src/Strata.Cli -- index build "index.sqlite" "D:\ExampleApps" --root "E:\ExampleApps"
dotnet run --project src/Strata.Cli -- index status "index.sqlite"
```

Add `--progress` to `index build` to print phase and count updates to stderr.
The final status remains on stdout. Ctrl+C requests cancellation. A canceled
build exits with code 130 and preserves the previous index.

The build command refreshes the specified index file. Select only roots you
intend to read. Directory redirects are skipped and reported. The index and its
write sidecars are excluded from traversal. Refresh explicitly to observe
changes. A failed directory read reports a coverage issue and retains previously
observed descendants as stale when available. A successful listing can remove
entries no longer observed. Absence from the index does not prove deletion.

An explicit `index build <database> --all-volumes` selects the enumerated volume
roots. Previously selected volumes that disappear remain in the index as
unavailable, with their prior entries marked stale. Use this option only in an
authorized isolated environment with disposable volumes. An explicit-root build
replaces the selected root set.

All-volume builds save the volume identities and mount paths. A volume with
multiple mounts is indexed through one root, so its contents are not counted
again under a parent mount. An explicit selection never expands to other volumes.

## Coverage and roles

```powershell
dotnet run --project src/Strata.Cli -- index coverage "index.sqlite"
dotnet run --project src/Strata.Cli -- index coverage "index.sqlite" --path "D:\ExampleApps\InkPad"
dotnet run --project src/Strata.Cli -- index role "D:\ExampleApps\InkPad\Cache\session.tmp"
```

Coverage reads saved observations without opening indexed paths. It reports fresh
and stale counts, known logical bytes, unknown sizes, enumerated directories,
EXE and shortcut metadata counts, role totals, root scopes and issues. A path
can be within a selected root, partly intersect selected roots, or be outside
them. A selected root does not imply every descendant was read. Check path gaps
and issues before interpreting a zero count. Volume selection describes the
enumerated volumes at refresh time, not guaranteed access to all disk contents.

For all-volume indexes, coverage, scoped pages, unknown-role storage and
installation-scoped search and maps resolve mount aliases using the saved
topology. For example, if `D:\ExampleMount` and `E:\` were saved as mounts
of the same volume and `E:\` is the indexed root, a query for
`D:\ExampleMount\InkPad` reads observations under `E:\InkPad`. The lookup
does not open either path or check whether the alias still exists. A changed
mount can make saved aliases outdated. Retained observations can be stale,
and an unavailable volume remains unknown. Review the saved topology and gaps
before interpreting results. See [storage views](StorageViews.md) for pages,
unknown-role storage and maps.

The `Metadata` section breaks down EXE and LNK observations separately for fresh
and stale entries, in totals, roots and roles. Collected means a saved PE record
or shortcut target exists. Missing means no saved observation exists. It cannot
establish whether enrichment was requested, since changes can invalidate prior
evidence. The remaining counts distinguish unavailable or empty PE resources,
unavailable, unsupported or oversized shortcuts, changes during reading and
conflicting shortcut targets. A conflict is not a collected target.

`index role` explains a path-based hint without reading the file or requiring
an index. For example, `Saves\slot.sav` suggests `Save`, while `Cache\notes.json`
remains `Unknown` without settings context. `Settings\options.json` suggests
`Settings`. Roles include `Personal`, `Content`, `Executable`, `Resources`, `Log`,
`Temporary` and `Cache` where evidence supports them. A role does not identify
an owner or establish that a file is safe to remove. Unknown is a valid result.

Coverage reports journal configuration and retention. A configured journal alone
does not start a watcher or recover missed events. Use
[explicit monitoring](IndexMonitoring.md) to watch saved roots. See
[the journal](IndexJournal.md) and [explicit changes](IndexChanges.md) for
boundaries and commands.

## Executable and shortcut evidence

Use `--metadata` only with selected program roots. Include an authorized
shortcut folder as another root if needed. The all-volume command does not
accept this option.

```powershell
dotnet run --project src/Strata.Cli -- index build "index.sqlite" "D:\ExampleApps" --root "D:\ExampleLinks" --metadata
dotnet run --project src/Strata.Cli -- index evidence "index.sqlite" "InkPad"
dotnet run --project src/Strata.Cli -- index recommend "index.sqlite" "D:\ExampleApps\InkPad"
dotnet run --project src/Strata.Cli -- index recommendations "index.sqlite" "D:\ExampleApps\InkPad"
```

Use `index recommendations` to review a saved snapshot offline. It returns a
JSON row for each folder directly containing an indexed EXE, including stale
entries. Optional absolute paths add views such as a product root whose EXEs
all live under `bin`. Each row contains the folder and either the single-folder
recommendation or a `Blocked` reason. A tie is a valid result. The command
does not open the recorded files or change the index. Keep this output private.
For comparisons, use the same snapshot and extra paths and record the plugin
settings. A change in the number of suggestions alone cannot measure accuracy.

The opt-in refresh reads EXE version resources and parses local Windows
shortcuts up to 1 MiB. It records the product, company, original filename,
file and product versions when available. It skips shortcut arguments and
never activates the shell or opens a shortcut target through the link.
Target paths can disclose locations outside the selected roots. Keep the
database and derived reports private.

To collect metadata for individual indexed files, supply their absolute paths
explicitly. This command checks size and modification time against the saved
observation. For an all-volume index it also checks the saved mount identity
before and after each read. A missing or changed volume, a stale ancestor or
an incomplete input prevents the whole batch from being committed. Refresh the
affected root before retrying. Enrichment leaves the overall scan timestamp unchanged.

```powershell
dotnet run --project src/Strata.Cli -- index enrich "index.sqlite" "D:\ExampleApps\InkPad\InkPad.exe" "D:\ExampleLinks\InkPad.lnk"
```

Evidence queries match paths and explanations, including product names.
`IndexedPathMatch` means a shortcut names an observed executable by full
path. `TargetNotIndexed` can mean a target is outside the chosen roots.
Stale or incomplete observations are flagged separately. When local and
relative paths disagree, `ShortcutConflict` shows both candidates and the
coverage for each. Even a single indexed candidate leaves that conflict
unresolved. Network paths and unsupported formats yield no target.
`index recommend` uses current saved PE fields to corroborate eligible
candidates under the same rules as `browse --explain --pe`. Matching product
and original filename fields can add four points without resolving baseline
ties or crossing a higher score boundary. A distinctive trailing product stem
can qualify a direct unresolved candidate at score 10. Technical and
maintenance candidates remain excluded. A current, unambiguous shortcut directly
referencing an eligible interactive candidate can add two points. The combined
bonus cannot resolve a baseline tie or cross an existing higher score boundary.
Conflicting or stale links do not boost scores. Neither source establishes
installation identity, changes catalog choices or establishes ownership.
All three views work offline.

For all-volume indexes, `index evidence` retains the recorded shortcut target
and shows its resolved indexed path when a saved mount alias differs.
`index recommend` and product cards use the same saved path mapping to match
shortcuts to indexed executables. This does not verify the current mount or
establish installation identity. Conflicting targets remain unresolved even
if both resolve to the same path. Unavailable, stale or incomplete observations
cannot corroborate a candidate. A coverage gap at any intermediate mount
blocks a recommendation through that alias. A fully observed direct path can
still be evaluated without credit for the blocked shortcut.
For an alias match, both the shortcut and
executable observations must be at least as recent as the last change in
volume identity, availability or mount paths. Checking an unchanged map
keeps that evidence current. Older snapshots use the saved enumeration time.

Repeat `--metadata` on each enriched refresh. Plain builds omit optional
fields on freshly listed files. Imported modify and move events invalidate
the affected fields. An offline event retains observations as stale.

## Search

```powershell
dotnet run --project src/Strata.Cli -- index search "index.sqlite" "InkPad" --name
dotnet run --project src/Strata.Cli -- index search "index.sqlite" "InkPad" --path
dotnet run --project src/Strata.Cli -- index search "index.sqlite" "settings" --name --installation "D:\ExampleApps\InkPad"
```

Search reads the saved index without probing recorded paths. Name search is the
default. General search and status query SQLite directly. Substring searches
can scan rows. Review and unscoped storage analysis
can materialize the snapshot in memory. The installation option restricts
results to the selected path and its
descendants through the same index used for general search. Path containment
does not establish that the installation owns a result.

Review coverage issues and stale labels before interpreting results.
`Covered by selected root` describes the configured path scope, which can still
contain inaccessible or skipped directories. Installation search distinguishes
a scope inside a selected root, a parent containing selected roots and a scope
outside the selection. It reports the snapshot time, whether the scope itself
has a saved entry and the count of stale entries across the scope, even when
the query returns no matches. A saved entry may itself be stale. Check standard
error for missing observations, access issues and monitoring gaps before
interpreting an empty result.

See [storage views](StorageViews.md) for maps, unknown-role storage, volume topology,
scoped pages and offline reports.
