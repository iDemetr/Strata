---
name: doc-gardener-tool
description: Run Strata documentation checks before and after editing Markdown or project memory.
---

# Documentation checks

Use the global `doc-gardener` skill when installed for editorial rules.

From the repository root, run [CheckDocs](scripts/CheckDocs.cs) with .NET 10
before and after documentation edits.

```powershell
dotnet run --file .agents/skills/doc-gardener-tool/scripts/CheckDocs.cs
```

Exit 0 means the checks passed.
Exit 1 reports errors with file and line locations.

The checker covers root guides, the tests guide, and Markdown under `docs`, `.agents/memory`,
`.agents/state` when present, and `.agents/skills`.
During traversal it skips reports, `docs/archive`, and reparse entries.
It checks local inline links, personal profile paths, skill headers, line limits and duplicate
D/P headings across checked files.
The limits are 120 lines for AGENTS.md, 150 for skills, and 200 for skill references.
Use `## D<number>` in each `docs/decisions/D<number>.md` and
`## P<number>` in `.agents/memory/PITFALLS.md`.
Keep IDs stable and link a superseded decision to its successor.
Check anchors, reference-style links and editorial accuracy manually.
