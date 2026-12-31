---
name: tests
description: Select Strata checks and their required isolation.
genre: reference
mode: DocumentMode
status: live
---

# Tests

The full suite and UI exercises require a disposable VM without host data.
For recognition changes, check a positive fixture and a near miss.

## Builds

```powershell
dotnet build src/Strata.Cli
```

This builds Core and CLI without running the CLI.
For the desktop build, follow the [x64 solution instructions](../README.md#build-and-run).

## Test selection

| Behavior | Test classes | Positive / near miss |
| --- | --- | --- |
| Rule scoring or precedence | `DetectionTests` | Specific rule / conflicting rules |
| Application or game discovery | `DiscoveryTests`, `DiscoveryHypothesisTests` | Matching executable / maintenance executable alone |
| Data folder role | `FolderInspectorTests` | Save file / misleading substring |
| Owner matching | `OwnershipTests`, `FolderLinksTests` | Matching owner / similar name or two locations |
| Snapshots or former owners | `HistoryTests` | Stable identity / missing collection or damaged history |
| Catalog launch | `CatalogLaunchTests` | Selected dummy copy / missing or changed executable |

Inspect the selected tests and their dependencies for side effects before choosing a check.
Prefer in-memory fictional fixtures with no side effects.
Use a disposable VM for tests requiring process or system access, or mock those operations.

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName~Strata.Core.Tests.DetectionTests"
```

Expect all selected tests to pass and exit 0.

For [COV-6](../docs/specifications/CoverageSpecification.md#cov-6-history-and-reconciliation),
inspect [EventContinuityTests](Strata.Core.Tests/EventContinuityTests.cs) and
[IsolatedHistoryTests](Strata.Core.Tests/IsolatedHistoryTests.cs).
The former uses in-memory observations. The latter uses file fixtures through
`ConfinedFixture`, which rejects reparse points and checks paths before and after operations.
Inspect its implementation and the called code before running. File fixtures require disposable
isolation with fictional data and verified real path boundaries.

```powershell
dotnet test tests/Strata.Core.Tests --no-restore --filter "Requirement=COV-6"
```

The filter selects tagged cases only. A passing run supplies evidence for those cases.
`CatalogLaunchTests` launches a dummy executable.
`HistoryTests.JunctionIsAnAliasForOneObservedInstallation` and
`FolderLinksTests.DoesNotFollowDirectoryRedirects` create junctions with `cmd /c mklink /J`.
Excluding these cases does not establish safety for the remaining fixtures.
Pure file fixtures require a temporary sandbox with real path boundaries checked before
and after resolving links. Process, OS and registry tests require isolation or mocks.

## Manual backup and restore

Inspect [BackupArchiveTests](Strata.Core.Tests/BackupArchiveTests.cs) and
[CliBackupTests](Strata.Core.Tests/CliBackupTests.cs). These cases cover standalone
archives, overlapping selections, equal bytes in distinct roots, Unicode, empty
files, cache saves, corruption, traversal, conflicts and failed creation.
They use `ConfinedFixture` and write fictional files. Inspect its implementation
and the called code before running. Run only in disposable isolation after
checking real path boundaries before and after resolving links. Do not run these
tests against personal data.

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName~BackupArchiveTests|FullyQualifiedName~CliBackupTests|FullyQualifiedName~EntityBackupTests|FullyQualifiedName~EntityContractTests"
```

The filtered run covers the minimum M4 scenario, including the [shared selection adapter](Strata.Core.Tests/EntityBackupTests.cs). Advanced restore and automatic discovery are deferred.

## Synthetic CLI smoke

Use a disposable VM or equivalent isolation without host data.
The [script](scripts/Smoke.cs) builds the CLI and creates, moves and deletes temporary fixtures.
Smoke.cs recursively deletes its temporary tree and does not check for redirects.
Verify fixture boundaries before launch.

```powershell
dotnet run --file tests/scripts/Smoke.cs
```

Expect `PASS` and exit 0 for discovery, ownership, two snapshots and read-only history tracing.

## Scanner comparison

Run the legacy scanner comparison only in a disposable VM without host data.

```powershell
dotnet test tests/Strata.Core.Tests -c Release --filter "FullyQualifiedName~DiscoveryComparisonTests.CompareImmediateChildren" --logger "console;verbosity=detailed"
```

Expect hits, extras and misses against independently defined fixture paths.
Timing and thread allocations describe only the measured fixture. Avoid fixed timing thresholds.
For authorized read-only discovery, see the [topology report](../docs/guides/RecognitionReports.md#recognition-topology-report).
Keep private reports under `docs/reports/` outside Git.
