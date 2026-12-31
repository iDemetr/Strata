---
name: entity-selections
description: Consume scoped entity observations and persist user selections in Core.
genre: reference
mode: DocumentMode
status: live
---

# Entity selections in Core

Use [ModuleRegistry.BuildEntities](../../src/Strata.Core/Plugins/Contracts/EntityCapabilities.cs)
with a scoped `PathIndexDocument` to resolve selections without opening indexed paths.
The projection materializes the supplied snapshot in memory.
Rebuild it with the same observations to apply changed settings or enabled packs.

## Keep user choices

Store the bytes from [UserSelections.Serialize](../../src/Strata.Core/Entities/UserSelections.cs)
privately and pass `UserSelections.Parse(bytes)` to the next build.
The caller owns storage and its lifetime independently of the application catalog.

| Record | Identity and scope |
| --- | --- |
| SelectedLocation | Assign one GUID per selected location. Use a canonical absolute path and kind `File` or `Directory`. Reuse the GUID across sets. |
| DataSet | Keep its GUID when editing the label. Supply location GUIDs, optional catalog copy GUIDs and the user edit time. |
| Catalog copy | A missing copy remains an unresolved association. A replacement needs its own catalog GUID. |
| ProductData | Supply installation IDs in their own namespace. A metadata match remains unverified. |
| Index observation | An unselected resource has a projection-local ID. Persist the explicit selection when the user chooses a discovered location. |

A selected location identifies user intent at a path.
Revalidate the actual target before any operation.
An association with an installation never selects all its files.

## Consume a selection

```csharp
var graph = modules.BuildEntities(index, selections, catalog, evidence);
var id = dataSet.EntityId;
var selection = graph.Select(id);
var analysis = selection.ByRole();
var review = modules.ReviewEntities(graph, id);
```

[Select](../../src/Strata.Core/Entities/EntityGraph.cs) expands membership and containment once
per node, including overlapping selections.
Read the original entities and their facts from `Subjects` and the resolved resources from `Items`.
Inspect `Unsupported` even for mixed results.
Check `Incomplete`, individual resource states and scoped gaps before interpreting totals.
`KnownFileBytes` includes `StaleFileBytes` and excludes unknown sizes and directory entries.
`UnknownFileSizes` counts missing sizes, including unobserved selected files.
History gaps describe event continuity separately.
A resource may appear under several roles, so summing role groups can double count it.

## Extend detection

Register a bundled `IEntityDetector` with a stable module ID and per-entity key.
Return proposals with a type ID, display label, observed member IDs and evidence.
Core records the module as the source and treats proposals as candidates.
Consumers match resource capabilities independently of the type and optional properties.
Protection and suggestions confer no permission to modify a target.

[EntityContractTests](../../tests/Strata.Core.Tests/EntityContractTests.cs) exercises
the [shared contract](../specifications/Entities.md) with an unfamiliar detector.
The archive preview resolves resources without reading source files.
Pass the selection to `BackupArchive.Create` for M4 backup.
Core rejects empty or unsupported selections and observation gaps, then rechecks source
paths. Restore uses an explicit destination. See
[LIFE-2](../specifications/Lifecycle.md#life-2--back-up-and-restore-selected-data).
