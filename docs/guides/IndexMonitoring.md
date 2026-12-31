---
name: index-monitoring
description: Collect indexed inventory and explicitly monitor saved roots.
genre: reference
mode: DocumentMode
status: live
---

# Inventory, cards and monitoring

Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) first.
The commands below are for disposable fictional data in an isolated VM.
Do not run monitoring or native inventory checks on the owner's real PC.

## Inventory

```powershell
dotnet run --project src/Strata.Cli -- index inventory "index.sqlite" --root "D:\ExampleApps" --save-observations --observations "observations.json" --summary
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" --summary
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" "observations.json" --summary
dotnet run --project src/Strata.Cli -- index inventory "all-volumes.sqlite" --all-volumes --registry --packages --summary
```

Select one or more `--root` values or `--all-volumes`. The latter enumerates
available volumes and mounts, subject to access and redirect boundaries.
Add `--progress` to inventory to display progress on stderr. The report remains
on stdout. Ctrl+C requests cancellation during indexing. Check the command's
exit status before using its output.
`index volumes [--summary]` previews volume and mount counts without building
an index. Inventory accepts `--catalog <file>` and `--history <file>` to
include saved choices. With a catalog, `--verify-catalog` explicitly requests
executable identity verification during refresh. Replay accepts `--catalog`,
`--history` and `--registry` and never verifies catalog executables. Verified
catalog identities require fresh verification during each refresh.
In an all-volume refresh, a catalog entry can use another mount of the same
volume. Strata checks both mounts before and after hashing the indexed executable.
The card keeps the recorded folder and shows the indexed executable. If two
catalog copies resolve to that file, neither receives a verified identity.
With `inventory --verify-catalog`, a verified copy receives PE and shortcut
evidence only for its selected executable. Ambiguous shared-directory observations
remain separate. A redundant single-executable observation is folded into the
verified copy only when its evidence can be retained without loss, including in
a configured binary directory or an architecture directory beneath it.
Inventory collects bounded, normalized evidence from fresh indexed Steam and
application manifests. `--registry` additionally requests read-only uninstall
registration observations and `--packages` requests current-user Windows package
registrations. Neither is required for basic indexing. Failures and limits appear
as issues. A successful command does not establish full coverage.

`--save-observations` explicitly stores normalized private inventory records in
the SQLite index. It does not store identity proofs. Without this option,
inventory does not persist the records in SQLite. `--observations <new-json>`
independently exports them to a new file and refuses to overwrite an existing one.
The JSON limit is 16 MiB. Export occurs after the SQLite commit, so an export
failure cannot undo the database write. Check the command status before replay.
Without a JSON argument, `inventory-report` reads the saved SQLite records.
Use `--registry` on the report to include saved registry evidence when applicable.
Replay does not reopen recorded paths.

Observations belong to one index revision. Any subsequent index write, including
a monitoring checkpoint, invalidates the saved observations and exported JSON.
Collect inventory again and re-export if a new JSON file is needed. Older JSON
without a revision must be replaced with a fresh export. New versions can read
legacy SQLite indexes. Older binaries can read them until `--save-observations`
adds the SQLite extension, which they do not recognize. Keep indexes and
observations private.

## Cards

```powershell
dotnet run --project src/Strata.Cli -- index cards "index.sqlite" --summary
dotnet run --project src/Strata.Cli -- index cards "index.sqlite" --sources "observations-sources.json" --catalog "catalog.json" --history "history.json"
```

Cards project saved index evidence, optional supplied sources, catalog choices and
passports. `--sources` accepts an array of source records, not the complete
inventory observation document. Registry sources require `--registry` for
this command. Cards retain separate instances and unresolved or conflicting
evidence. A source claim or shared name does not authorize actions or establish
exclusive ownership. This offline view never verifies catalog executables,
launches programs or opens indexed paths.

AppX manifest and registry display versions are retained as source observations.
Current attached package records also contribute versions to `SourceVersions`,
with their source, identity and observation time. These remain separate from
user-entered catalog versions. When an AppX manifest disagrees with a current
WindowsPackageManager name or known version, the card retains the conflict as
evidence. The conflict prevents automatic grouping and leaves the inferred
package version unset. User-confirmed catalog choices are preserved.

On all-volume snapshots, registry locations, package directories and manifest
paths can refer to another saved mount of the same volume. Reports resolve
these paths against the saved map and retain the original location in the
evidence. A trailing directory separator is accepted. An offline mount, a gap
along the path or an observation older than the mount assignment prevents
an alias match. Selected-root indexes do not expand their scope.

## Recognition packs

`index cards`, `index inventory` and `index inventory-report` accept repeatable
`--pack <json>` and `--disable <id>` options. The options can appear in either
order. A disabled pack contributes no hints for that invocation. Packs are read
on demand and are not saved in observations. `index watch` does not accept them.
See [local recognition packs](Plugins.md#local-recognition-packs) for the format.

For example, replay the same fictional observation export with and without the
[`example-orbit` pack](Plugins.md#local-recognition-packs) to compare hints.
Use an isolated workspace with fictional data containing a `Profiles` folder
with a `.profile` file. Omit `--summary` to inspect the hints.

```powershell
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" "observations.json"
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" "observations.json" --pack example-pack.json
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" "observations.json" --disable example-orbit --pack example-pack.json
```

Pack hints preserve their source and conflicts. They cannot establish ownership
or authorize launching or cleanup.

## Monitoring

```powershell
dotnet run --project src/Strata.Cli -- index watch "index.sqlite"
dotnet run --project src/Strata.Cli -- index watch "index.sqlite" --installers
dotnet run --project src/Strata.Cli -- index watch "index.sqlite" --metadata
```

Watch explicitly starts monitoring the saved roots. Stop with Ctrl+C.
Notifications are hints checked against directory listings. Startup, overflow,
unavailable sources and periodic reconciliation can cause fresh listings.
Intervals without events remain gaps even after a successful listing. Offline
observations remain stale. All-volume indexes also check volume topology;
mount reuse must not transfer old evidence to a different volume.
When two volumes exchange drive letters, the monitor records a `SourceRebound`
gap for each affected root. The next cycle checks for changes missed between
the directory listing and the new subscriptions.

Without `--metadata`, startup can reuse cached PE and shortcut observations for
unchanged files. After queue overflow, a notification with no path or an
interrupted cycle, the next successful reconciliation invalidates those
observations across all monitored roots. Cards stop using the old shortcut
targets. Entries that could not be listed retain their history as stale.

If a file moves and the original name is reused in the same batch, the monitor
checks the listing again and records a `ReconciledWithoutEvents` gap. It does
not infer a sequence of journal events from the final names. If a Core caller
retries an interrupted cycle on the same monitor, the next successful cycle
refreshes the listing and records the same gap from the last checkpoint.
Restarting the monitor records `MonitorStopped`.

If listings remain readable while notifications are unavailable, Strata records
a `SourceUnavailable` gap. It rechecks the affected root when the interruption
starts, at five-minute reconciliations and on reconnect. Unchanged size and
timestamps cannot establish that the previous PE or shortcut data is current.
Fresh listings discard that cached metadata unless it is collected again.
Inaccessible entries retain their last observations as stale.

With `--metadata`, monitoring refreshes eligible EXE and LNK files within the saved
roots at startup, after event loss and on reconnect. Verified live changes refresh
the individual file. When the target mount changes hands, reconciliation
discards the cached shortcut target and reads the shortcut again if metadata
collection is enabled. For a shortcut with conflicting targets, a change to
either target's mount invalidates the entire saved pair. Adding an unrelated
mount preserves the conflict. Temporary read failures are retried at the next reconciliation.
Stale or inaccessible entries remain uncertain.
This option is independent of `--installers` consent and does not request manifest,
registry or package inventory refresh.

The optional installer mode asks separately for each newly detected candidate.
Enter `yes <prompt-id>` or `no <prompt-id>` at the interactive console.
Tracking starts only after consent and a fresh process identity check. It cannot
recover activity before consent. Attribution is limited to the installer and
demonstrably related processes. Each extended session writes one JSON report
as a line on stdout. Redirect stdout to a private JSONL file if multiple sessions
may be tracked. Keep the console interactive for consent.

The collector retains up to 100,000 file operations and up to 48 MiB of
JSON-escaped file paths per session. This leaves space for process and operation
details within the passport import limit. If the next operation would exceed
either limit, attribution stops and the report is marked partial.
Partial reports cannot be attached to a passport.

With the CLI already built, the following captures only the report stream in the
isolated VM. Use a new private file and stop the watch before reading it.

```powershell
dotnet run --no-build --project src/Strata.Cli -- index watch "index.sqlite" --installers > "reports.jsonl"
```

Diagnostics are written to stderr. `TraceStartedUtc` records when tracing
started. Reports may contain sensitive paths. See
[manual passport association](InstallationHistory.md#attach-an-installer-report).
After closing the output file, use its report's `SessionId` to select a session
for association. This is separate from the prompt ID used for consent.
Stopping before tracked processes finish or canceling before completion can
produce a partial report. Event loss may be reported late, so a trace with
loss discards file attribution and records the coverage gap. No missing
activity is reconstructed.
Native watcher, registry, package and installer behavior requires isolated VM
verification. Source-level tests alone do not verify those integrations.
