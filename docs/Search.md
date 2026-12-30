# Local index search

The index stores names, paths, logical file sizes and modification times from explicitly selected
roots. It is a point-in-time view. It does not start a watcher or infer ownership.
Keep the index private because paths can disclose local information.
See the [coverage specification](CoverageSpecification.md) for the target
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

`index role` explains a path-based hint without reading the file or requiring
an index. For example, `Saves\slot.sav` suggests `Save`, while `Cache\notes.json`
remains `Unknown` without settings context. `Settings\options.json` suggests
`Settings`. Roles include `Personal`, `Content`, `Executable`, `Resources`, `Log`,
`Temporary` and `Cache` where evidence supports them. A role does not identify
an owner or establish that a file is safe to remove. Unknown is a valid result.

Coverage reports journal configuration and retention. Its monitoring field is
`NotAssessed`. A configured journal records explicitly imported changes only,
within its selected roots and retention window. It does not start a watcher or
recover missed events. See [the journal](IndexJournal.md) and
[explicit changes](IndexChanges.md) for boundaries and commands.

## Executable and shortcut evidence

Use `--metadata` only with selected program roots. Include an authorized
shortcut folder as another root if needed. The all-volume command does not
accept this option.

```powershell
dotnet run --project src/Strata.Cli -- index build "index.sqlite" "D:\ExampleApps" --root "D:\ExampleLinks" --metadata
dotnet run --project src/Strata.Cli -- index evidence "index.sqlite" "InkPad"
dotnet run --project src/Strata.Cli -- index recommend "index.sqlite" "D:\ExampleApps\InkPad"
```

The opt-in refresh reads EXE version resources and parses local Windows
shortcuts up to 1 MiB. It records the product, company, original filename,
file and product versions when available. It skips shortcut arguments and
never activates the shell or opens a shortcut target through the link.
Target paths can disclose locations outside the selected roots. Keep the
database and derived reports private.

To collect metadata for individual indexed files, supply their absolute paths
explicitly. This command checks size and modification time against the saved
observation. It rejects missing, stale or changed inputs without committing a
partial batch. It leaves the overall scan timestamp unchanged.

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
contain inaccessible or skipped directories. A missing result can reflect an
incomplete or old index. Refresh and inspect status to evaluate coverage.

## Storage map

```powershell
dotnet run --project src/Strata.Cli -- index map "index.sqlite"
dotnet run --project src/Strata.Cli -- index map "index.sqlite" --installation "D:\ExampleApps\InkPad"
dotnet run --project src/Strata.Cli -- index applications "index.sqlite" "history.json"
```

The map reports recursive logical file sizes by directory and extension.
Candidate totals identify possible logs, temporary files and caches by name.
Personal documents, saves and protected file types are excluded from these
candidate estimates. Unknown sizes and stale observations are reported
separately. Candidate file examples are limited to 100 and the report marks
truncation. Safe removal bytes remain unverified.

The application view uses the latest saved history observations and the same
index. It includes explicitly linked folders and reports overlapping scopes
as shared bytes for each affected copy. A file is counted once per copy even
when its scopes overlap. Tentative identities, uncovered scopes and coverage
issues remain visible. These figures describe path containment and logical
sizes. They do not establish ownership, physical disk allocation or permission
to remove data. Keep all output private.

The application view withholds totals for a copy when its selected executable
or installation scope cannot be matched to fresh indexed metadata. Missing or
stale linked scopes are also withheld and listed as unverified. A metadata
match cannot prove that the same installation still occupies the path.

See [index changes](IndexChanges.md) for explicit event batches and
[directory review](DirectoryReview.md) for unresolved folder evidence.
The [selective journal](IndexJournal.md) retains imported changes for selected
indexed roots within the configured retention period.

## Unknown-role storage

```powershell
dotnet run --project src/Strata.Cli -- index unknown "index.sqlite" "D:\ExampleApps\InkPad" --limit 5
```

`index unknown <index> <absolute-directory> [--limit N]` reads the saved
index only. Supply a canonical absolute directory path. The optional positive
integer limit defaults to 20 buckets. The command does not open indexed paths.
It includes files whose path-based role is `Unknown`, regardless of ownership.
Known-role files and directory sizes are excluded. Each file belongs to the
immediate child directory bucket or the direct-file bucket for the requested
directory. For example, an unknown file in `InkPad\Data` contributes to `Data`,
while one directly in `InkPad` contributes to the direct-file bucket.

The JSON ranks buckets by fresh known logical bytes, then by path. Fresh and
stale counts, known bytes and unknown-size file counts are separate. Totals cover
all matching files, including buckets omitted by the limit. The report includes
omitted totals and bucket count, scope coverage, relevant issues and path gaps.
Missing observations cannot establish zero actual usage. Unknown role does not
establish unknown ownership or permission to remove data. See
[SEM-05 and SEM-06](StorageSemantics.md#sem-05-unknown-role-storage-summary) for
the contract and fictional examples.

## Volume topology

Explicit roots select only those directory trees. `--all-volumes` enumerates
Windows volume identities and mount paths, including mapped network drives when
their identities can be resolved. Multiple mounts of one volume are recorded as
aliases and the shortest mount is selected as its root. Enumeration failures
and unavailable volumes remain visible in the saved topology. Previously
observed entries on an unavailable volume are retained as stale where possible.
A reused mount must not transfer the old volume's observations to the new one.
A changed mount can rebase retained entries as stale and discard their metadata.
Enumeration does not guarantee access, complete coverage, or knowledge of
unmounted volumes' contents. An explicit-root refresh replaces the selection.
See the [coverage contract](CoverageSpecification.md).

An existing nonempty index without volume identities cannot be converted to
all-volume tracking in place. If a displaced volume has no safe mount path,
refresh also refuses the update. Create a separate database to preserve the
previous observations. A configured journal can additionally prevent changes
to its scope or volume identity.

## Scoped pages

```powershell
dotnet run --project src/Strata.Cli -- index page "index.sqlite" "D:\ExampleApps\InkPad" --query "settings" --limit 50 --offset 0
```

The page reads saved observations under a canonical absolute scope. The optional
query matches path substrings. Limits range from 1 to 1000 and default to 100.
Offset defaults to zero. The report includes total matches, truncation,
scope observation, stale counts, issues and path gaps. Gap and issue lists are
bounded to 1000. Saved shortcut relationships remain unverified or conflicting.
Pages do not establish ownership. Refreshing between requests can change ordering
and totals. See [offline corroboration](Corroboration.md) for supplied evidence.

Installation search and map restrict SQLite reads to the requested subtree.
They still materialize the matching entries or subtree for projection.
Unscoped map and other snapshot-based views can materialize the full index.
Legacy JSON must be decoded in full even for scoped reads. Paging bounds the
returned entries, not all work needed for counts and coverage.

## Offline reports

Use [offline product data and continuity reports](OfflineReports.md) to examine
saved evidence and supplied observations without opening indexed paths.
