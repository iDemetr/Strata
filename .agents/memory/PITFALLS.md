---
name: pitfalls
description: Recurring Strata failure modes and fixes
genre: trap
mode: DocumentMode
status: live
---

# Pitfalls

## P1 A null detection can hide a conflict

`Evaluate` returns null for a tie as well as for no match.
Inspect `Explain` for `Outcome` and `Candidates`.
[DetectionEngine](../../src/Strata.Core/Logic/Detectors/DetectionEngine.cs) and
[DetectionTests](../../tests/Strata.Core.Tests/DetectionTests.cs) show the distinction.

## P2 An explicit owner appears in inspect but is absent from discovery

[FromApplicationFolders](../../src/Strata.Core/Library/AppLibrary.cs) accepts explicit folders.
Discovery requires sufficient executable evidence from enabled sources in supported locations.
Check status, ambiguity, source configuration and Browse issues before changing matching.
A partial browse cannot establish absence. See [D7](../../docs/decisions/D7.md) and
[DiscoveryTests](../../tests/Strata.Core.Tests/DiscoveryTests.cs).

## P3 A returning program still appears only in history

[Trace](../../src/Strata.Core/History/CollectionHistory.cs) reads stored product paths as names
without visiting them. Compare results after the next successful snapshot on a disposable
collection. See `TraceKeepsFormerOwnerWithoutTouchingOrRescanningCollection` in
[HistoryTests](../../tests/Strata.Core.Tests/HistoryTests.cs).

## P4 An existing report does not prevent a full system scan

[RunLegacyScan](../../src/Strata.Cli/Program.cs) calls `Refresh` before opening the report with
`CreateNew`. A file conflict can therefore be reported after scanning the profile.
Do not use a live scan to reproduce this. Compare synthetic inputs only in a disposable VM
as described in the [test guide](../../tests/README.md).

## P5 A green comparison can include legacy false positives

[DiscoveryComparisonTests](../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs) checks
repeatability for both scanners, but only `Discover` must equal the expected set.
Inspect legacy extras and misses in detailed output. Run the comparison only in a disposable
VM without host data, as required by the [test guide](../../tests/README.md).
A faster run with changed classification needs a separate accuracy review.

## P6 A quiet index can look complete

Zero matches within selected roots cannot establish disk-wide absence. A quiet journal cannot
establish continuity across a gap. Consult [coverage](../../docs/specifications/CoverageSpecification.md)
and [D7](../../docs/decisions/D7.md) before reporting absence.
In a fictional collection, check a product outside priority roots and an omitted journal interval.
Keep both unknown until the same location and interval have been observed successfully.
Compare with that successful observation before reporting absence.

## P7 Skipping a missing source can make a partial backup look complete

The former LIFE-2 wording allowed missing files to be skipped. Once selection is fixed,
an unavailable source must fail the whole backup. Decide explicit exclusions before
fixing the selection, preserve prior copies and report the failure. A partial archive
must never count as full coverage for deletion.
See the [backup plan](../../docs/plans/BackupPlan.md#first-delivery).

## P8 High save-path overlap can hide entirely missed games

Large games can dominate path totals while others have no matches.
Folder hints, test-only `.sav` files and markers can also make detection look stronger than it is.
Compare unhinted index output separately from unlabeled replay.
Review per-game coverage and gaps alongside unique paths under
[COV-7](../../docs/specifications/CoverageSpecification.md#cov-7-compare-data-recognition-against-an-external-reference).
