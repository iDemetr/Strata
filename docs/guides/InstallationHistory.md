---
name: installationhistory
description: Installation history and passports.
genre: reference
mode: DocumentMode
status: live
---

# Installation history and passports

Collection history records successful observations of a fixed set of collection
roots. A missing path does not prove an uninstall. An unavailable or failed root
does not replace the last successful snapshot. Keep the history and catalog
private because they contain local paths and user choices.
See [COV-6](../specifications/CoverageSpecification.md#cov-6-history-and-reconciliation) for the
reconciliation contract.

## Capture and inspect

Use the following fictional paths only in an isolated environment with disposable
data. The catalog is optional. When supplied, use the same catalog for subsequent
snapshots of that history.

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\ExampleApps" "history.json" --catalog "catalog.json"
dotnet run --project src/Strata.Cli -- history installations "history.json"
dotnet run --project src/Strata.Cli -- history owners "D:\ExampleData\InkPad\Saves" "history.json"
dotnet run --project src/Strata.Cli -- passport list "history.json"
dotnet run --project src/Strata.Cli -- passport show "history.json" <passport-id>
```

Installation timelines distinguish catalog identities from tentative matches.
Folder associations come from explicit catalog choices and include the first and
last observation dates for each consecutive run of successful snapshots.
An association that disappears and later returns has separate intervals.
A relink within a continuous run retains the interval and shows the latest
observed installation path. Historical links do not establish current ownership.
Recognition metadata may suggest continuity, but identical metadata can describe
different copies. Ambiguous matches can be omitted from passports.

A passport records dated observations of the selected executable, version when
available, components and explicitly linked folders. A catalog identity can
record changes in observed path or version. These describe observations of the
verified catalog copy, including an explicit relink or executable selection.
Tentative observations do not produce confirmed changes or accept associations.
Missing from the latest snapshot means not observed. It does not establish
uninstallation or authorize any action.

## Record external evidence

After a successful absence observation, an operator can record a confirmed
external uninstall using the installation ID from the timeline. Supply a
round-trip ISO-8601 timestamp with an offset, after the last observation and no
later than now. Strata records the supplied source and does not uninstall anything.
If the installation is observed again, the earlier evidence remains in history
and no longer establishes a current confirmed uninstall. After another absence,
the operator may record a new, later event with its own source and date.

```powershell
dotnet run --project src/Strata.Cli -- history confirm-uninstall "history.json" <installation-id> "2026-01-02T12:00:00.0000000+00:00" "Operator confirmation"
dotnet run --project src/Strata.Cli -- history uninstalls "history.json"
```

Use the actual event time for the example above. A confirmed catalog passport
that was observed in the latest snapshot can also receive an explicitly confirmed
shortcut or registry association. Supply a reference and concise evidence.
These commands do not inspect shortcuts or the registry. Do not include file
contents, raw traces, credentials or unrelated names in evidence.

```powershell
dotnet run --project src/Strata.Cli -- passport add "history.json" <passport-id> shortcut "InkPad shortcut" "Operator verified target" --confirm
dotnet run --project src/Strata.Cli -- passport add "history.json" <passport-id> registry "Example registration" "Operator verified copy" --confirm
```

Evidence is user-supplied and can be stale. Review its source and date before
relying on it. No passport evidence authorizes launch, cleanup or restoration.
Passports remain in the history after an installation stops appearing, regardless
of any detailed file journal.

## Attach an installer report

Extended installer tracking is available only through explicit
`index watch <index> --installers` in an isolated VM. See
[monitoring and inventory](IndexMonitoring.md). Consent is requested for each
new installer candidate and starts observation only after acceptance. A stopped
report can be associated manually with a currently observed confirmed catalog
copy whose saved executable identity is available. After the watch output file
is closed, select the report's `SessionId` from the JSONL file. This ID identifies
the trace session and differs from the consent prompt ID and passport ID.

```powershell
Get-Content "reports.jsonl" | ForEach-Object { $_ | ConvertFrom-Json } | Select-Object SessionId, @{Name='Name';Expression={$_.Launch.Name}}, @{Name='ProcessId';Expression={$_.Launch.ProcessId}}, ConsentUtc, Status
$passportId = Read-Host "Passport ID from passport list"
$sessionId = Read-Host "SessionId from the report list"
Get-Content "reports.jsonl" | dotnet run --no-build --project src/Strata.Cli -- passport installer "history.json" $passportId --session $sessionId --confirm
```

The selector reads standard input through the end of the file. It requires unique,
nonempty session IDs, at most 4096 reports and at most 64 Mi characters per report.
The CLI streams JSON and keeps the selected report in memory. An invalid or
oversized report anywhere in the input prevents changes to history.
For a single report, including a legacy report without a session ID, use
`passport installer <history> <passport-id> --confirm` with the report on standard
input. Association applies only to the selected report. The command rejects incomplete reports
with gaps, invalid timestamps or unsupported file operations and rejects duplicate
session IDs. A root launch is
identified by its process ID and start time and can be associated only once per
history, even with a different consent time, session ID or passport.
The report is operator supplied and its origin is not
authenticated. Association records the saved catalog executable, hash and
snapshot number (`AfterSnapshotCount`). On reload, all three must agree with
the same catalog copy in that snapshot, even after a later move or change of
entry point. Older attachments without a snapshot number require a matching
path and hash together in at least one verified snapshot of that copy.
This check opens no recorded path. It does not establish ownership or authorize
cleanup. Keep reports and history private.

Reports record the consented root process and observed descendants with their
start and stop times. A child can outlive its parent. File events must match a
recorded process lifetime. New attachments with a session ID require a process
tree. Legacy imports without a session ID may omit the tree only when all events
belong to the root. Previously stored evidence remains readable.

An installer can change a file without a separate write. For a successful
[Windows create request](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/nf-wdm-zwcreatefile),
the report distinguishes a new file (`Create`), a new directory (`DirectoryCreated`),
replacement of an existing file (`Supersede`) and overwriting it (`Overwrite`).
Opening an existing file adds no change. A separate successful transfer of
one or more bytes adds a `Write` event.

A completed open request can report a missing name or path before the installer
creates a file. With an empty result or `FILE_DOES_NOT_EXIST`, these
[Windows status codes](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-erref/596a1078-e883-4972-9bbc-49e60bebca55)
add neither a change nor a gap. A later write still requires a successful open.
Access denial, failed writes and incomplete requests keep the report partial.

A rename affecting a known tracked file object makes the trace incomplete.
A rename through another handle with the same nonzero `FileKey` invalidates the
old path attribution for subsequent writes. Without a key, the handles cannot
reliably be linked. An undetected rename is not positive proof of attribution.

## Relationships between copies

`history relationships` lists directed observations across snapshots.
`passport show` includes incoming and outgoing relationships for one passport.
Each row identifies its snapshot, time, source, evidence and status.
Use IDs from `passport list` for two distinct confirmed copies observed in
the latest snapshot.

```powershell
dotnet run --project src/Strata.Cli -- history relationships "history.json"
dotnet run --project src/Strata.Cli -- passport relate "history.json" <app-id> <engine-id> Uses "Vendor manifest" "Requires this engine copy" --confirm
dotnet run --project src/Strata.Cli -- passport relate "history.json" <server-id> <game-id> ChildOf "Operator" "Dedicated server for this copy" --confirm
dotnet run --project src/Strata.Cli -- passport relate "history.json" <app-id> <engine-id> Uses "Operator" "Manifest refers to another copy" --disputed --confirm
```

* A new catalog snapshot observes `Contains` from a verified parent folder
  to a nested copy. Each keeps its own passport. Containment says nothing
  about ownership or use.
* Matching SHA-256 values for verified selected executables suggest
  `PossibleDuplicate`. An operator can also record this hypothesis. Neither
  source merges IDs, choices or histories.
* Record `Uses` from consumer to dependency, `Distributes` from distributor
  to product and `ChildOf` from child to parent. These are operator statements.
  Add `--disputed` before `--confirm` to contest one of these three kinds.
  Both statements remain visible for that direction and snapshot.

Statements apply to the referenced snapshot only. Older snapshots gain no
inferred relationships. A replacement at the same path cannot inherit the
old passport's relationships. Keep source descriptions concise and private.

## Delete a passport

```powershell
dotnet run --project src/Strata.Cli -- passport delete "history.json" <passport-id> --confirm
```

This removes the passport, its associations and every relationship involving
that passport from the history file. A deletion
marker prevents the same identity from automatically recreating the passport on
rescan. A tentative identity can change when continuity cannot be established.
The marker does not suppress a different confirmed catalog identity. Deletion
does not remove snapshots, catalog entries, application files, sibling passports
or backups. Old snapshots are never replayed to rebuild deleted passports.

## Compare snapshots and trace possible owners

Use these fictional paths only in an isolated environment with disposable data.

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\Apps" "artifacts\apps.json"
dotnet run --project src/Strata.Cli -- trace "D:\Data\InkPad\Settings" "artifacts\apps.json"
```

For a fixed set of collections, specify additional roots explicitly.

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\Apps" "artifacts\multi.json" --root "E:\Apps"
```

All roots must be available for a successful snapshot. Keep the same root set
for subsequent snapshots. Identity hints compare recorded evidence across
snapshots and may suggest a move, rename, replacement or ambiguity. They do
not prove installation identity or authorize actions.

Repeat `snapshot` after changing the collection.
One JSON file holds capture times, product paths and installation observations for the fixed set of roots. Observations include product type and executable names, lengths and modification times.
Data files are not copied. Catalog checks read executable contents to verify
their hashes. Keep this history private.
A missing product could have moved, changed names or acquired a different directory layout.
`trace` shows name matches in the latest and earlier snapshots and the last observation time.
It neither rescans the collection nor updates the history file.

For past explicit folder links, including after a confirmed external uninstall,
use `history owners <folder> <history>`. It reads the saved history and does
not require the folder to exist. Links appear when snapshots include the
catalog. See [recording external evidence](#record-external-evidence),
[relationships between copies](#relationships-between-copies) and
[passport deletion](#delete-a-passport).
Deletion retains a marker that suppresses automatic recreation for the same
identity on rescan. A tentative identity may change and produce a new passport.
