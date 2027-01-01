---
name: specialized-recognition
description: Review game progress and add-on candidates through the shared recognition model.
genre: guide
mode: DocumentMode
status: live
---

# Specialized recognition

The bundled detectors use saved index evidence. They produce candidates with sources,
relationships and safeguards through the [shared entities](../specifications/Entities.md).
See [SEM-08 and SEM-09](../specifications/StorageSemantics.md#sem-08-distinguish-progress-from-other-data)
and [D17](../decisions/D17.md) for the criteria and design.

## Configure detectors

Use the module IDs listed by `plugins`. Each can be disabled independently for one
invocation with `--disable <module>`.

| Module | Candidate |
| --- | --- |
| `game-progress` | Game progress and save slots |
| `game-mods` | Game modifications |
| `app-plugins` | Application plugins |
| `browser-extensions` | Browser extensions |

```powershell
dotnet run --project src/Strata.Cli -- plugins
dotnet run --project src/Strata.Cli -- index discover-data index.json --files
dotnet run --project src/Strata.Cli -- index discover-data index.json --files --disable game-progress
```

Use an isolated fictional index for the examples. `GameProgress` is a specialized
candidate role. A general `Save` role can remain when the progress detector is
disabled. A progress candidate can overlap cache or other roles. Inspect evidence
and safeguards before selecting data. Instructions,
manifests and private settings alone do not establish add-on value or ownership.

## Review a passport

Use a catalog copy ID from the installation passport. Supply the saved index and
catalog used for the review. Optional `--evidence <json>` supplies product data
evidence. Repeat `--disable` to omit multiple detectors.

```powershell
dotnet run --project src/Strata.Cli -- passport addons history.json <copy-id> index.json --catalog catalog.json
dotnet run --project src/Strata.Cli -- passport addons history.json <copy-id> index.json --catalog catalog.json --save-names --confirm
dotnet run --project src/Strata.Cli -- passport addons history.json <copy-id> index.json --catalog catalog.json --pick "C:\Fiction\Game\mods\Example\data.pak"
```

Replace placeholders with fictional fixture inputs in an isolated environment.
The first command lists candidates and their evidence. The second explicitly
retains names in the passport without selecting files. The third previews an
explicit selection of fresh associated files and does not write or copy them.
Repeat `--pick` for additional files. Names and file picks cannot be combined.
Unresolved associations remain uncertain. A candidate grants no permission to
copy or remove data. Backup requires the separate [selection workflow](EntitySelections.md).
File picks require a currently observed host and fresh associated files.
Retained names contain no files. Stale or unresolved evidence cannot establish
ownership or authorize a backup. These commands do not verify that an add-on
can be downloaded again.
