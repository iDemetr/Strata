# GLOBAL RULES

## Mandatory safety invariant

This applies to every agent before any verification, including after compaction,
restart or handoff. Reread this file and pass this rule to every subagent, requiring
them to reread it before work.

- On the owner's real Windows PC, allow only necessary read-only discovery, scanning
  and analysis of authorized program roots and metadata. Never launch discovered
  software or installers, write to real targets or profiles, change permissions,
  OS configuration, services or registry, delete or move user data, start active
  watchers, install, uninstall or restore software.
- Other tests require disposable isolation with fictional data. Pure file fixtures
  may use a temporary sandbox only when real path boundaries are checked before
  and after resolving links. Tests that can affect processes, programs, the OS
  or registry require an isolated VM or equivalent environment without host data,
  or mocks. Real uninstall, restore and system actions require that isolation.
- Repository source edits, builds, documentation and private local reports under
  `docs/reports` are permitted workspace outputs. Starting a repository build or
  test runner does not authorize launching target programs. If isolation or path
  boundaries cannot be established, fail closed, continue safe work and report
  skipped checks accurately.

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
issue or use [the board guide](TASKS.md) to find work in GitHub Issues.
Use [strata-work](.agents/skills/strata-work/SKILL.md) for claims, blockers and verification.
GitHub Issues is the sole tracker. Keep public updates in English and redact local data.
The [README](README.md) describes the current CLI and WinUI application.

## Code map

Keep C# and .NET 10 on Windows. CLI and Desktop call Strata.Core directly.

| Question | Entry point |
| --- | --- |
| Which command reads or writes a path? | [Program.cs](src/Strata.Cli/Program.cs) |
| Why does a program appear in both `scan` and WinUI? | [ApplicationDiscovery.Discover and Browse](src/Strata.Core/Library/ApplicationDiscovery.cs) |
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
- Keep machine paths, inventories and new scan reports out of Git.

## Verification

Use [strata-verify](.agents/skills/strata-verify/SKILL.md) to select checks within
the safety invariant. Full tests and UI exercises require an isolated VM.
Include a positive fixture and a near miss for recognition within verified isolation.

The CLI build covers Core and CLI. The x64 build includes Desktop.
For workspace-only changes, use the relevant documentation checks.
