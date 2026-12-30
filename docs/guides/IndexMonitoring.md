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
dotnet run --project src/Strata.Cli -- index inventory "index.sqlite" --root "D:\ExampleApps" --observations "observations.json" --summary
dotnet run --project src/Strata.Cli -- index inventory "index.sqlite" --all-volumes --registry --packages --summary
dotnet run --project src/Strata.Cli -- index inventory-report "index.sqlite" "observations.json" --summary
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
`--history` and `--registry` and never verifies catalog executables.
Inventory collects bounded, normalized evidence from fresh indexed Steam and
application manifests. `--registry` additionally requests read-only uninstall
registration observations and `--packages` requests current-user Windows package
registrations. Neither is required for basic indexing. Failures and limits appear
as issues. A successful command does not establish full coverage.

`--observations` creates a new file and refuses to overwrite an existing one.
It contains private paths and evidence. The report command uses saved observations
with the matching index refresh time and does not reopen recorded paths.
Do not publish the index or observations.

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

With `--metadata`, monitoring refreshes eligible EXE and LNK files within the saved
roots at startup, after event loss and on reconnect. Verified live changes refresh
the individual file. Temporary read failures are retried at the next reconciliation.
Stale or inaccessible entries remain uncertain.
This option is independent of `--installers` consent and does not request manifest,
registry or package inventory refresh.

The optional installer mode asks separately for each newly detected candidate.
Enter `yes <prompt-id>` or `no <prompt-id>` at the interactive console.
Tracking starts only after consent and a fresh process identity check. It cannot
recover activity before consent. Attribution is limited to the installer and
demonstrably related processes. Extended trace reports are written to stdout.
Diagnostics are written to stderr. `TraceStartedUtc` records when tracing
started. Reports may contain sensitive paths. See
[manual passport association](InstallationHistory.md#attach-an-installer-report).
Stopping before tracked processes finish or canceling before completion can
produce a partial report. Event loss may be reported late, so a trace with
loss discards file attribution and records the coverage gap. No missing
activity is reconstructed.
Native watcher, registry, package and installer behavior requires isolated VM
verification. Source-level tests alone do not verify those integrations.
