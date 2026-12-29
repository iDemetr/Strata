---
name: strata-verify
description: Verify Strata discovery, folder roles, ownership, collection history, and CLI behavior. Use after changing recognition rules or commands, when reproducing a false positive, or when comparing the two scanners on identical inputs.
---

# Verify Strata

Run the commands below from the repository root in PowerShell on Windows with the .NET 10 SDK. Check `dotnet --list-sdks` if the SDK is in doubt.

## Choose the xUnit coverage

| Changed behavior | Test class | Include a counterexample |
| --- | --- | --- |
| Rule scoring or precedence | `DetectionTests` | Conflicting rules or a partial match |
| Application or game discovery | `DiscoveryTests` | Maintenance executable alone or an executable one level too deep |
| Data folder role | `FolderInspectorTests` | Conflicting signals or a misleading substring |
| Owner matching | `OwnershipTests` | Shared publisher, similar name or two locations |
| Snapshots or former owners | `HistoryTests` | Missing collection, damaged history or unchanged bytes after a read |

For a rule change, add a reproducible positive case and a false-positive check to the relevant class. Use fictional paths or a disposable directory. Assert the classification and the evidence or owner that distinguishes the cases.

Use the class name to focus a run while iterating. Run the full suite before reporting a cross-cutting change.

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName~DiscoveryTests"
dotnet test tests/Strata.Core.Tests
```

## Exercise the CLI

Run this check when discovery, inspection, history or the command-line interface changes.

```powershell
dotnet run --file .agents/skills/strata-verify/scripts/Smoke.cs
```

The script builds the CLI and creates a temporary collection, separate saves and a history file. It takes no paths. It checks that `scan --inspect` finds only Star Voyage and InkPad, identifies the game as the sole possible owner of the saves, and skips a setup tool and a nested executable. It snapshots the collection twice, moving the game outside it between snapshots. The editor stays in the collection. The second snapshot must report the game as missing. Its absence does not prove uninstallation. Finally, `trace` must identify the former owner and leave the history byte-for-byte unchanged.

Expect a `PASS` line and exit code 0. On failure, identify the command and failed expectation. Keep any reproduction in a fresh temporary directory. Never substitute installed software, real profile data, or a system-wide scan for these fixtures.

## Refresh the recognition report

After a relevant real recognition run on authorized program roots, refresh
`docs/reports/latest.html` using the [README instructions](../../../README.md#recognition-topology-report).
Keep reports private and excluded from Git. Do not scan personal folders or
run discovered files. Routine builds and synthetic tests do not require a real scan.

## Compare scanners

For changes to traversal, filtering or scanner cost, run the comparison in Release mode with detailed output.

```powershell
dotnet test tests/Strata.Core.Tests -c Release --filter "FullyQualifiedName~DiscoveryComparisonTests.CompareImmediateChildren" --logger "console;verbosity=detailed"
```

Both scanners see the same [synthetic collection](../../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs).
Define the expected paths independently of the scanners, especially for nested `bin` folders.
Check the Legacy and Discovery rows for hits, extras and misses first.
The test checks repeatability for both, but requires exact coverage only for Discovery.
Compare legacy paths before assembly with the keys in the discovered library.
The medians of five measured runs include set construction and measure allocations on
the current thread. They cannot establish peak process memory or real disk accuracy.
Avoid fixed timing thresholds.

Report the commands run, observed classifications, any misses or unexpected matches, and checks left unrun. Keep local paths and software inventories out of tracked files.
