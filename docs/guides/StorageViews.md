---
name: storageviews
description: Storage views.
genre: reference
mode: DocumentMode
status: live
---

# Storage views

Run commands from the repository root. Read the
[safety invariant](../../AGENTS.md#mandatory-safety-invariant) first.
Use disposable fictional data in isolation for commands that write an index.
These views read saved observations. See the [index guide](Search.md) for scope.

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
[SEM-05 and SEM-06](../specifications/StorageSemantics.md#sem-05-unknown-role-storage-summary) for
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
See the [coverage contract](../specifications/CoverageSpecification.md).

An existing nonempty index without volume identities cannot be converted to
all-volume tracking in place. If a displaced volume has no safe mount path,
refresh also refuses the update. Create a separate database to preserve the
previous observations. A configured journal can additionally prevent changes
to its scope or volume identity.

## Scoped pages

```powershell
dotnet run --project src/Strata.Cli -- index page "index.sqlite" "D:\ExampleApps\InkPad" --query "settings" --freshness stale --limit 50 --offset 0
```

The page reads saved observations under a canonical absolute scope. The optional
query matches path substrings. Limits range from 1 to 1000 and default to 100.
Offset defaults to zero. Use `--freshness fresh` or `--freshness stale` to
filter saved entries before counting matches and applying the offset. The
default `all` includes both. Freshness describes the saved observation.
The query does not check the live file. `Total` and `Truncated` reflect both
filters. `StaleEntries`, scope coverage, issues, monitoring gaps and path gaps
describe the whole requested scope even on an empty page. Path gap and issue lists are
bounded to 1000. Saved shortcut relationships remain unverified or conflicting.
For EXE and LNK files, `MetadataOutcome` names the corresponding bucket in
`index coverage`. For example, `PeUnavailable` records an unsuccessful read.
For files without saved metadata, the outcome distinguishes three cases.

| EXE or shortcut outcome | Meaning |
| --- | --- |
| `ExeNotRequested`, `ShortcutNotRequested` | The listing recorded the file without requesting a metadata read for it. |
| `ExeInvalidated`, `ShortcutInvalidated` | An earlier observation was discarded, for example after a move, modification or plain refresh. This does not prove that the contents changed. |
| `ExeMissing`, `ShortcutMissing` | The saved row has no absence reason. Older snapshots can contain these rows. |

Enriching a file replaces its absence reason with the read outcome. Older
Strata builds that expect only metadata objects or null cannot read rows with
the new absence markers. Use the same or a newer build for subsequent reads.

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
