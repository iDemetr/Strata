---
name: coverage-specification
description: Disk coverage and freshness requirements.
genre: reference
mode: DocumentMode
status: live
---

# Coverage specification

This is the target contract for interpreting index coverage. The current
[search documentation](../guides/Search.md) describes the implemented commands and their
limits. The selected-collection work in
[#54](https://github.com/iDemetr/Strata/issues/54) is an incremental step toward
this contract. Explicit all-volume inventory and monitoring still report access
failures, skipped boundaries and continuity gaps.

## COV-1 Scope

The whole-namespace view must account for every accessible volume and mounted
location in the authorized namespace. Record the enumeration time, volume and
mount identities, aliases, exclusions and discovery failures. Follow mount
boundaries only when authorized and avoid cycles and duplicate counting through
aliases. Conventional application and data roots may be indexed first to make
results available sooner. They cannot establish completeness for a volume.

An explicit selection covers only its declared roots. Show that scope on every
result and distinguish a path inside it, a path intersecting it and a path
outside it. Never silently widen selection. A root or mount that cannot be
enumerated remains unknown.

For example, indexing `D:\Apps` cannot establish that `D:\Portable` is empty.
If a mounted volume beneath `D:\Apps` is inaccessible, its contents remain
unknown even when the parent listing succeeds.

## COV-2 Independent dimensions

Report these dimensions independently for each scope and relevant subtree.

| Dimension | Required interpretation |
| --- | --- |
| Physical enumeration | Selected or discovered scope, successful listings, skipped boundaries, failures and unobserved descendants. |
| Semantic role | Supported role hypotheses and unresolved roles. Record whether optional metadata was requested, collected, unavailable or invalidated. |
| Relationships | Evidence and uncertainty for ownership, usage and provenance. A listing or role alone establishes none of them. |
| Change and freshness | Observation times, fresh, stale or unavailable state, snapshot times, selective journal scope and retention, and known continuity gaps. Preserve the last successful observation when access fails. |

Use [StorageSemantics](StorageSemantics.md) for role and relationship rules.
A fresh listing with no metadata can have complete listing coverage and unknown
ownership. An offline volume retains its last observations as stale and cannot
be treated as empty or uninstalled.

## COV-3 Counts and unknown subtrees

Every coverage percentage must identify its scope, unit and denominator.
Separate observed files, known logical bytes, unknown sizes, stale observations
and unenumerated subtrees. Never assign zero bytes to an unobserved subtree.
When the total population is unknown, report measured counts and gaps instead
of a whole-volume percentage. Logical bytes do not measure physical allocation.

For generic subtree sizes, include direct and nested files once and report
incomplete or stale totals alongside the ranking. A directory with a 3-byte
direct file and a nested 7-byte file has 10 known logical bytes. If the nested
directory failed enumeration, show 3 observed bytes and the gap.

The unknown-role summary follows
[SEM-05](StorageSemantics.md#sem-05-unknown-role-storage-summary), including its
direct-file bucket, fresh-byte ranking, deterministic ties and omitted totals.
Ownership and role are independent of each other.

## COV-4 Query boundaries

Use SQLite for scoped, bounded search and aggregation. Apply scope and freshness
filters in queries, limit result pages and report truncation. Scoped streaming
aggregation is permitted. Avoid loading the entire namespace for a search or a
largest-subtree view. Keep path containment
separate from ownership. A query returning no rows must expose relevant coverage
gaps and stale records so absence is not interpreted as proof.

For example, searching an indexed root with one denied child returns no matches
for an unknown filename while reporting the denied child. Searching a disjoint
root must not return that child as a gap within the queried scope.

## COV-5 Optional enrichment and privacy

Directory listings and basic metadata do not authorize reading file contents,
version resources or shortcut targets. Require explicit selection for enrichment,
retain provenance and invalidate evidence when its source changes. Keep paths,
metadata, databases and derived reports private. Never publish machine inventories
or infer permission to act from a role or an ownership hint.

For example, a plain scan may list an executable without its product name.
An authorized enrichment can add that name, but a subsequent changed file must
not retain the old evidence as current.

Inventory may collect bounded manifest evidence from fresh indexed entries.
Registry and package observations require separate opt-ins. Record source and
observation time, report unavailable sources and retain contradictions. Saved
observations must not cause recorded paths to be opened during reporting.
See [inventory and monitoring](../guides/IndexMonitoring.md).

## COV-6 History and reconciliation

Keep application and folder snapshots by default. Detailed file journaling is
selective and time-limited. Continuous monitoring and event continuity are
separate from stored journal configuration. Extended installer tracking requires
consent for each launch and attribution only to the installer and demonstrably
related processes. Do not start a watcher as a side effect of search or coverage.

An explicit monitor verifies notifications against fresh listings and reconciles
after gaps. A successful reconciliation updates current observations without
inventing events in the gap. A reused mount must not inherit another volume's
observations. Attaching an operator-supplied installer report requires explicit
confirmation and a currently observed confirmed catalog copy. The report remains
unauthenticated evidence and cannot authorize actions.

**Selected collection.** A failed root read must preserve the last successful
snapshot. Compare a resumed collection with that snapshot. Do not mark an
installation as uninstalled because its root is offline.
See [IsolatedHistoryTests](../../tests/Strata.Core.Tests/IsolatedHistoryTests.cs)
for the confined file cases.

**Index.** After an event gap, reconcile the affected scope with a fresh listing.
The listing updates the current view while the interval remains unobserved.
Retain the gap in history without reconstructing missing events.
Failed reconciliation preserves the last successful snapshot as stale.
A configured journal with no monitoring must report continuity as unassessed.
See [EventContinuityTests](../../tests/Strata.Core.Tests/EventContinuityTests.cs).

Only a successful relevant listing can support absence within that scope,
and absence alone cannot prove uninstall.
The [history guide](../guides/InstallationHistory.md) describes collection snapshots.
The [offline report guide](../guides/OfflineReports.md#continuity) describes supplied index observations
replayed in memory without updating the saved index.
The xUnit trait `Requirement=COV-6` selects in-memory replay tests and two history
cases using sandboxed fictional files. Follow [test selection and safety](../../tests/README.md#test-selection).

See [D7](../decisions/D7.md),
[D11](../decisions/D11.md)
and [D13](../decisions/D13.md)
for the selected-root, coverage and tracking decisions.

## COV-7 Compare data recognition against an external reference

Compare save detection with Ludusavi manifest paths as an imperfect external reference.
Strata runtime discovery MUST remain independent of Ludusavi and manual hints.
The comparison does not authorize actions or establish ownership or data value.

Keep the experiments separate.

- Run recognition on an unchanged real index without hints, then compare its output with the reference.
- Replay only paths and sizes without labels as a separate experiment.
  Do not treat replay results as evidence of live discovery.

Report the comparable scope, unique paths and games, and counts of fully, partially and
never matched games.
Per-game macro coverage is the unweighted mean of each game's matched fraction of comparable
reference paths.
State denominators, duplicate handling, observation times and gaps.
Keep unmatched or unavailable reference paths distinct from confirmed misses.
Review apparent extras and misses manually.
Do not report precision without labeled negatives.
A replay containing every manifest path and no unrelated neighbors cannot measure false positives.
Use [#65](https://github.com/iDemetr/Strata/issues/65) to track repeatable measurement.

A Save role, a recommendation, an ownership relationship and a completed backup are separate
claims requiring separate evidence.
High overlap does not establish complete detection for each game.
The local private comparison at b4e2547 is recorded in
`docs/reports/ludusavi-b4e2547.md`.
Its private inventory and measurements are excluded here.

## Evidence

[VolumeCoverageTests](../../tests/Strata.Core.Tests/VolumeCoverageTests.cs) targets
mount aliases, unavailable volumes and explicit selection in COV-1.
[IndexCoverageTests](../../tests/Strata.Core.Tests/IndexCoverageTests.cs) targets
scope reporting and SQLite parity in COV-2 through COV-4.
[NamespaceAcceptanceTests](../../tests/Strata.Core.Tests/NamespaceAcceptanceTests.cs)
combines two-volume updates with interrupted continuity. These links identify
test sources, and do not establish a passing run.
