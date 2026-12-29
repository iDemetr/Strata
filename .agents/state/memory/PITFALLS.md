# Pitfalls

## P1 A null detection can hide a conflict

Two rules may pass their thresholds even though `Evaluate` returns null.
[DetectionEngine](../../../src/Strata.Core/Logic/Detectors/DetectionEngine.cs) only exposes a unique winner through that API.
Inspect `Explain` for `Outcome` and `Candidates`.
[DetectionTests](../../../tests/Strata.Core.Tests/DetectionTests.cs) distinguishes `NoMatch` from `Ambiguous`.

## P2 An explicit owner appears in inspect but disappears in scan

[FromApplicationFolders](../../../src/Strata.Core/Library/AppLibrary.cs) accepts the supplied application folder without checking for an executable.
[Discover](../../../src/Strata.Core/Library/ApplicationDiscovery.cs) needs a qualifying file directly inside a child of the collection.
Check the product list before changing name matching.
See `IgnoresUnrelatedFilesAndApplicationsOutsideImmediateChildren` in [DiscoveryTests](../../../tests/Strata.Core.Tests/DiscoveryTests.cs).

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
