# Strata work board

[Backlog.md](https://github.com/MrLesk/Backlog.md) stores each issue in its own file.
Browse [active tasks](backlog/tasks) or [completed work](backlog/completed) directly.
The [work guide](.agents/skills/strata-work/SKILL.md) covers assignment, dependencies and handoff.

From the repository root in PowerShell, install the pinned tool once with Node.js and npm.

```powershell
npm.cmd ci --prefix tools/tracker --ignore-scripts --no-audit --no-fund
```

```powershell
.\backlog.cmd task list --ready --unassigned --sort priority --limit 5 --plain
.\backlog.cmd task flow --plain
.\backlog.cmd browser
```

For the optional local board open the loopback address printed by `browser`.
Stop the server with Ctrl+C. Keep the listener on loopback.
The imported records use their import time as the creation date.
Their final summaries preserve the original verification results.
