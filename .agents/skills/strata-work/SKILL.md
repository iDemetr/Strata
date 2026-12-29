---
name: strata-work
description: Find ready Strata tasks, claim or resume work, record dependencies, split independent assignments and close verified work with the local Backlog.md CLI. Use for planning, handoff and status queries.
---

# Work with Strata tasks

Use PowerShell at the repository root. The local `.\backlog.cmd` launcher runs the pinned CLI.
If it reports a missing installation, install once with Node.js and npm.

```powershell
npm.cmd ci --prefix tools/tracker --ignore-scripts --no-audit --no-fund
.\backlog.cmd --version
```

## Find work without reading the full board

```powershell
.\backlog.cmd task list -s "In Progress" --limit 5 --plain
.\backlog.cmd task list --ready --unassigned --sort priority --limit 5 --plain
```

Prefer the operator's requested scope. Check current owners before resuming.
`--ready` means unblocked work in the initial status. Use `--labels next` for the selected iteration.
Narrow a large queue with `--search`, `--labels`, `--skip` and `--limit`.
Use `task list --completed --search "snapshot" --plain` for past results.
`task flow --plain` shows what completion would unblock.
Run `.\backlog.cmd doctor` for duplicate IDs and dependency defects.
A direct ID lookup includes completed records.

## Claim and coordinate

Substitute the real ID and a unique worker name for the examples below.
Read one item and check its owner, dependencies and acceptance criteria.

```powershell
$id = 'STR-123'
.\backlog.cmd task view $id --plain
```

Pass the exact `Revision` you reviewed to every edit that replaces state.
If a revision or ownership check fails, reread and coordinate with the holder.
Do not use `--take-over` to resolve a race.

```powershell
.\backlog.cmd task edit $id --revision REVIEWED_REVISION -s "In Progress" -a "@worker-name"
```

Confirm the resulting status and owner before starting.
Use one coordinator for allocation across separate worktrees or clones.
Each worktree sees only its local files. Run `.\backlog.cmd doctor` after merging task changes.

Give each independent worker a goal, input files, write boundaries, contract and acceptance test.
Keep one writer per file. A reviewer can inspect the resulting diff independently.
The coordinator verifies integration and records the outcome.
When interrupted, leave a short `--append-notes` entry with the next check or blocker.

## Create and link work

```powershell
.\backlog.cmd task create "Explain a missed detection" -l discovery --ac "A fixture reproduces the miss"
```

Use one independently verifiable outcome per task.
Add `--parent STR-123` for a subtask or `--dep STR-123` if that task must finish first.
Use `--add-dep` on an existing item to preserve its other dependencies.
The CLI allocates IDs. Keep them stable when titles change.
Use `--ref` for a relevant repository path and `-d` for context the title cannot convey.
`--json` on list and view supports automation. Check native exit codes before consuming output.

## Finish

Reread the item. Check only verified criteria using their displayed numbers.
Record the test or observed result and any residual limitation in the final summary.
If a required check remains open, keep the item active and state why.

```powershell
.\backlog.cmd task edit $id --revision REVIEWED_REVISION --check-ac 1 -s Done --final-summary "Describe the actual verification here"
.\backlog.cmd task view $id --plain
.\backlog.cmd task archive $id
```

Archive only after confirming `Done`. Finished records move to `backlog/completed/`.
Archiving unfinished work removes it from the active board without completing it.
Check the move in `git status --short`. Include both sides when committing the task change.
Use the CLI for writes and keep the Markdown files readable without installing the tool.
