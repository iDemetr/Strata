# Pitfalls

## P1 A null detection can hide a conflict

Two rules may pass their thresholds even though `Evaluate` returns null.
[DetectionEngine](../../../src/Strata.Core/Logic/Detectors/DetectionEngine.cs) only exposes a unique winner through that API.
Inspect `Explain` for `Outcome` and `Candidates`.
[DetectionTests](../../../tests/Strata.Core.Tests/DetectionTests.cs) distinguishes `NoMatch` from `Ambiguous`.

## P2 An explicit owner appears in inspect but is absent from discovery

The earlier immediate-child-only behavior has been replaced by [D7](DECISIONS.md#d7-observe-selected-roots-and-preserve-identity-uncertainty).
[FromApplicationFolders](../../../src/Strata.Core/Library/AppLibrary.cs) accepts explicitly
selected folders. Discovery instead uses the enabled candidate source and requires
sufficient executable evidence in supported locations. A folder may appear in
`Entries` with insufficient evidence and be absent from `Library.Products`.
Check status, ambiguity, source configuration and Browse issues before changing
owner matching. A partial browse cannot establish that an installation is absent.
See [DiscoveryTests](../../../tests/Strata.Core.Tests/DiscoveryTests.cs).
## P3 A returning program still appears only in history

[Trace](../../../src/Strata.Core/History/CollectionHistory.cs) reads the specified data folder and history.
It uses stored product paths as names, without visiting those paths.
Compare results before and after the next successful snapshot on a disposable collection.
See `TraceKeepsFormerOwnerWithoutTouchingOrRescanningCollection` in [HistoryTests](../../../tests/Strata.Core.Tests/HistoryTests.cs).

## P4 An existing report does not prevent a full system scan

[RunLegacyScan](../../../src/Strata.Cli/Program.cs) calls `Refresh` before opening the report with `CreateNew`.
The command can scan the profile before reporting a file conflict.
Use [DiscoveryComparisonTests](../../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs) to compare scanners on synthetic inputs.

## P5 A green comparison can include legacy false positives

The [comparison](../../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs) checks repeatability for both scanners.
Only `Discover` must equal the expected set. Inspect the legacy extras and misses in detailed output.
A faster run with changed classification needs a separate accuracy review.

## P6 A quiet index can look complete

A consumer can mistake zero matches within selected roots for absence across the
disk. It can also mistake a journal with no events for continuous monitoring.
Neither result establishes coverage outside observed roots or during a gap.
[D7](DECISIONS.md#d7-observe-selected-roots-and-preserve-identity-uncertainty)
describes bounded discovery. Consult the [coverage specification](../../../docs/CoverageSpecification.md)
for coverage and freshness separately.

In a fictional collection, place a product outside the priority roots and omit a
journal interval. A zero count must remain unknown for the unobserved location
and interval. Compare with a successful observation of the same location and
interval before reporting absence. No live scan is needed to reproduce the
interpretation error.
