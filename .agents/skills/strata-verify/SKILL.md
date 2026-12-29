---
name: strata-verify
description: Verify Strata discovery, folder roles, ownership, collection history, and CLI behavior within the mandatory safety boundaries.
---

# Verify Strata

Read [AGENTS.md](../../../AGENTS.md) before verification, including after a handoff
or restart. Pass its safety invariant to every subagent and require a reread.
The owner's real PC is read-only for necessary authorized program discovery.
Never run target software, alter the OS or access personal data for testing.

## Choose a safe check

Inspect the current test source and its dependencies before running it. The
repository build and test runner are workspace operations. They do not authorize
launching discovered programs. Use fictional data only.

| Check | Isolation required |
| --- | --- |
| Pure in-memory rule tests | Review the selected tests for side effects first. |
| File fixtures | Disposable temporary sandbox with real path boundaries verified before and after resolving links. |
| Process, junction, system or registry behavior | Isolated VM or equivalent without host data, or mocks. |

If the required isolation cannot be established, skip the check and report it.
Do not treat a test's temporary directory as proof of confinement. Do not run
the full suite on the host as a substitute for isolated verification.

## Select scenarios inside verified isolation

Use these examples to select a positive case and a near miss. Review the
current test source and dependencies before selecting a class.

| Changed behavior | Test class | Positive / near miss |
| --- | --- | --- |
| Rule scoring or precedence | `DetectionTests` | Specific rule wins / conflicting rules remain ambiguous |
| Application or game discovery | `DiscoveryTests`, `DiscoveryHypothesisTests` | Matching executable / maintenance executable alone |
| Data folder role | `FolderInspectorTests` | Save file / misleading substring |
| Owner matching | `OwnershipTests`, `FolderLinksTests` | Matching owner / similar name or two locations |
| Snapshots or former owners | `HistoryTests` | Stable identity / missing collection or damaged history |
| Catalog launch | `CatalogLaunchTests` | Selected dummy copy / missing or changed executable |

For the current in-memory rule tests, review
[DetectionTests](../../../tests/Strata.Core.Tests/DetectionTests.cs) and its
dependencies first. If still free of side effects, select only that class.

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName~Strata.Core.Tests.DetectionTests"
```

The following tests require special care. `CatalogLaunchTests` builds and launches
a dummy executable. `HistoryTests.JunctionIsAnAliasForOneObservedInstallation`
and `FolderLinksTests.DoesNotFollowDirectoryRedirects` invoke `cmd /c mklink /J`.
Run them only in an isolated VM without host data or replace those operations
with mocks. A filter excluding them does not establish safety for other tests.
After reviewing the remaining fixtures and establishing their path boundaries,
a narrower selection can be made with the following filter.

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName!~CatalogLaunchTests&FullyQualifiedName!~HistoryTests.JunctionIsAnAliasForOneObservedInstallation&FullyQualifiedName!~FolderLinksTests.DoesNotFollowDirectoryRedirects"
```

This selection still includes file fixtures and is not approved for an unconfined
host. Use it only with the verified sandbox or equivalent isolation. Recheck
the exclusions when tests change. In an isolated VM, the full suite is
`dotnet test tests/Strata.Core.Tests`.

## Exercise the CLI

[Smoke.cs](scripts/Smoke.cs) builds and starts the CLI against temporary fictional
collections, moving fixture folders and writing history. Run it only in an
isolated environment with verified fixture boundaries and no host data.

```powershell
dotnet run --file .agents/skills/strata-verify/scripts/Smoke.cs
```

Expect a `PASS` line and exit code 0. The exercise checks discovery, ownership,
two snapshots and read-only history tracing. Never substitute installed software
or real profiles for the fixtures.

## Recognition reports and comparison

For an authorized read-only recognition run, follow the
[README instructions](../../../README.md#recognition-topology-report).
Keep reports private under `docs/reports`. Do not launch discovered files.
Routine builds and synthetic tests do not require a real scan.

[DiscoveryComparisonTests](../../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs)
also exercises the legacy scanner on fictional fixtures. Run only in an isolated
environment, never against the owner's real drives.

```powershell
dotnet test tests/Strata.Core.Tests -c Release --filter "FullyQualifiedName~DiscoveryComparisonTests.CompareImmediateChildren" --logger "console;verbosity=detailed"
```

Compare hits, extras and misses against the independently defined fixture paths.
Timing and thread allocations describe only the measured fixture. Avoid fixed
timing thresholds. Report commands run, results, unexpected matches and checks
skipped. Never report a partial selection as the full suite.
