# GLOBAL RULES

## Working with the operator

- Speak Russian in chat. Write all durable workspace material in English, including
  issues, skills and decisions. Preserve exact quotes, identifiers and UI literals.
- Answer the question first. Explain disagreements with evidence from code or a reproduction.
  A request for analysis alone does not authorize edits.
- Plan implementation and verification independently. Discuss choices that change
  product scope or affect user data before acting on them.
- Check `git status --short` before editing. Preserve existing work, including staged changes.
  Report gaps and distinguish confirmed behavior from assumptions.

## Knowledge base

Keep the session small. Start with the requested outcome. Load the relevant record or
procedure and follow its links as needed. If a skill is missing from the harness, open its
`SKILL.md` directly.

| Need | Read |
| --- | --- |
| Pick up, assign, split or close work | [strata-work](.agents/skills/strata-work/SKILL.md) |
| Understand a constraint or past trade-off | [Decisions](.agents/state/memory/DECISIONS.md) |
| Investigate a surprising result | [Pitfalls](.agents/state/memory/PITFALLS.md) |
| Change documentation, instructions or memory | [strata-docs](.agents/skills/strata-docs/SKILL.md) |

Keep a fact in one place. Record a durable choice with its reason and cost.
Keep a reproducible trap only while its mechanism can still cause harm.
Treat archived material as historical evidence. Verify it against the current code.

## Delegation and completion

The operator authorizes delegation for independent work.
Use the work guide for assignment and handoff. The coordinator owns integration,
checks the combined changes and verifies the user scenario before closing the issue.
For a change to instructions, ask a fresh reader to solve a concrete task from the docs.
Give them the question without the expected answer.

Run `git diff --check` and inspect new files separately.
Update the issue with evidence and unresolved blockers. State exactly what ran.
Never report a partial test run as the full suite.

# PROJECT RULES

## Start here

Read the [product brief](docs/PROJECT.md). For implementation work, inspect the assigned
issue or query [the board](TASKS.md) from the repository root in PowerShell.

```powershell
.\backlog.cmd task list -s "In Progress" --limit 5 --plain
.\backlog.cmd task list --ready --unassigned --sort priority --limit 5 --plain
```

Use [Backlog.md records](backlog) as the sole task tracker.
The board guide covers first-time setup. Keep task numbers stable.
The [README](README.md) describes the current CLI and WinUI application.

## Code map

Keep C# and .NET 10 on Windows. CLI and Desktop call Strata.Core directly.

| Question | Entry point |
| --- | --- |
| Which command reads or writes a path? | [Program.cs](src/Strata.Cli/Program.cs) |
| Why does a program appear in both `scan` and WinUI? | [ApplicationDiscovery.Discover and CreateEngine](src/Strata.Core/Library/ApplicationDiscovery.cs) |
| How does the window load and filter products? | [MainWindow.LoadAsync and ApplyFilter](src/Strata.Desktop/MainWindow.xaml.cs) |
| How are roles and possible owners found? | [FolderInspector](src/Strata.Core/Logic/Detectors/FolderInspector.cs) and [AppLibrary.BestMatches](src/Strata.Core/Library/AppLibrary.cs) |
| Where do thresholds and conflicts apply? | [EntityRules](src/Strata.Core/Logic/Detectors/Rules/EntityRules.cs) and [DetectionEngine.Explain](src/Strata.Core/Logic/Detectors/DetectionEngine.cs) |
| How does history handle missing paths? | [CollectionHistory.Update and Trace](src/Strata.Core/History/CollectionHistory.cs) |
| How does the legacy system scan work? | [SystemWatcher.Refresh](src/Strata.Core/SystemWatcher/SystemWatcher.cs), [FileSystemScanner](src/Strata.Core/Logic/Scanners/FSScanner/FileSystemScanner.cs) and [DetectionRules](src/Strata.Core/Configuration/DetectionRules.cs) |

## Data boundaries

- A score measures rule evidence. It cannot establish ownership probability or data value.
- `IsGhost` means the detector has not confirmed the entity. Missing paths, offline drives
  and failed scans cannot establish uninstallation. Preserve the last successful snapshot.
- Never authorize cleanup from a name, dictionary entry or lack of a known owner.
- Inspect read roots and write targets before running a command. Test on disposable fictional
  collections. Never write to real profiles or use `legacy-scan` for routine testing.
  Keep machine paths, inventories and new scan reports out of Git.

## Verification

Use [strata-verify](.agents/skills/strata-verify/SKILL.md) for rule changes, comparison
and a one-command CLI exercise. Include both a positive fixture and a near miss for recognition.

```powershell
dotnet --list-sdks
dotnet test tests/Strata.Core.Tests
dotnet build src/Strata.Cli/Strata.Cli.csproj
dotnet build Strata.slnx -p:Platform=x64
```

The CLI build covers Core and CLI. The x64 build includes Desktop.
Verify UI changes in a running window separately.
For workspace-only changes, run the relevant document and tracker checks.
