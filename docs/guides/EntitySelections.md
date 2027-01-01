---
name: entity-selections
description: Discover data across a saved index and select resources for review.
genre: reference
mode: DocumentMode
status: live
---

# Review data suggestions

## Discover across the saved index

Start without a catalog to review candidates across the saved index. The command
reads indexed observations and optional input records, without opening indexed files.
It does not copy data. Keep output private because it contains local paths.

```powershell
dotnet run --project src/Strata.Cli -- index discover-data "index.sqlite"
dotnet run --project src/Strata.Cli -- index discover-data "index.sqlite" --files --limit 50 --offset 0
```

The first command groups candidates by directory, primary role and observation state.
Use `--files` for individual paths. `--limit` and `--offset` page the results.
Inspect roles, sources, associations, assessments, known bytes and unknown sizes.
File roles can overlap, such as a save inside Cache. Directory groups can contain
multiple roles. Review `PathGaps`, `Issues` and the refresh time before interpreting
missing or stale observations. An unknown size is not zero.

Executable metadata or installation layout and application-data context can suggest
an association. A matching name elsewhere alone does not establish one. Shared
projects can retain several associations. The `data-value` module reports value
and reproducibility separately from association. Disable it with `--disable data-value`.
Read `GroupContext` sources alongside file roles. Neighboring indexed files can
suggest fixture, bundled resource or modification context. A save-like file in
a test structure can retain its role while receiving a different value assessment.
The structure does not prove purpose or ownership. Disabling `data-value` keeps
discovery and modification role hints available.
Optional `--catalog`, `--evidence`, `--selections` and `--history` supply recorded
copies, evidence, user choices and passports. `--installation` filters by an
association ID such as `evidence:<id>` or `copy:<id>`.
For a historical installation, find `passport:<32 hex digits>` in the associations
returned with `--history`. A historical link does not confirm current identity.
Unlinked candidates can still be selected with `--pick` using their exact paths.
Automatic evidence IDs are derived from indexed metadata and can change on refresh.
Do not treat them as permanent copy IDs.

For example, `AppData\Roaming\Nebula\settings.json` can be a candidate when
indexed executable metadata or layout supports Nebula. `Saved Games\Nebula\slot.sav`
provides additional context for a save. `Elsewhere\Nebula` alone provides no link.
Discovery sees only saved paths and supplied records. It cannot establish what exists
outside the indexed scope.

Repeat with exact observed file paths from the report to obtain a `ResourceSelection`.
Picks may span pages. They grant no permission to modify a file.

```powershell
dotnet run --project src/Strata.Cli -- index discover-data "index.sqlite" --pick "Q:\Games\Nebula\Cache\slot.sav"
```

See [SEM-07](../specifications/StorageSemantics.md#sem-07-discover-data-across-a-saved-index)
for the acceptance criteria. The installation-specific workflow follows below.

## Review one installation

`index suggest` reads a saved index and projects the shared entity graph for a
specific installation. Use `copy:<32 hex digits without hyphens>` for a catalog
copy or `evidence:<installation id>` for a supplied installation reference.
The optional catalog supplies copy
identity and explicit links. Optional evidence supplies product references and
relationships, including paths outside the installation. See [folder links](FolderLinks.md)
for catalog choices and [index search](Search.md) for saved coverage and metadata.

```powershell
dotnet run --project src/Strata.Cli -- index suggest "index.sqlite" "copy:<32 hex digits>" --catalog "catalog.json" --evidence "evidence.json"
```

Replace the placeholders with a saved index, catalog, evidence and copy ID.
`--catalog`, `--evidence` and `--selections` are optional inputs. The command
reads these files and prints JSON. It does not open indexed paths or copy data.
Keep the inputs and output private because they can disclose local paths.

Supply a catalog for a copy ID or evidence for an installation reference.
External data requires a recorded relationship, explicit catalog folder,
associated user set or linked detector within the observations. Role rules
alone do not link data to a copy.
`PathIndex.ReadRecognitionGraph` retains relevant installation and supplied
evidence or selection scopes. SQLite scans saved rows to filter them. Legacy JSON
is decoded in full. At most 25,000 entries may be retained, including supplied
evidence and selection scopes. Whole-volume scopes are rejected. Narrow the
collection or supplied scopes if the limit is exceeded.

Review `Groups` for paths, roles, logical bytes when known, observation state,
sources, associations, uncertainty and recommendations. `ByRole` summarizes
known file sizes and unknown-size counts separately for fresh and stale observations.
Roles may overlap, so adding role totals can double-count files. Check `Gaps`,
`HistoryGaps`, `VolumeFailures`, roots and refresh time before interpreting absence.
An unknown size is not zero. An unavailable or stale observation requires review
after refreshing. The index need not cover every location.
Check `InstallationBinding` even when `Groups` is empty. It describes the
recorded installation binding and does not verify the current executable.

Containment and role hints can suggest a resource, including a save under a cache
folder. They do not prove ownership or value. A similarly named folder outside
the installation needs relationship evidence or an explicit link. Shared and
conflicting associations remain visible. A catalog copy is joined to matching
evidence only when the executable metadata match is unique. Product name alone
does not identify a copy. Recommendations are prompts for review and grant no
permission to act.

After reviewing the report, repeat the command with one or more exact absolute
paths from `Groups`. The following example picks a fictional save from the report.

```powershell
dotnet run --project src/Strata.Cli -- index suggest "index.sqlite" "copy:<32 hex digits>" --catalog "catalog.json" --evidence "evidence.json" --pick "Q:\Games\Nebula\Cache\slot.sav"
```

The output includes a `ResourceSelection` for the chosen resources. Picks must
be canonical local paths present uniquely in that report. Picking a directory
expands its observed descendants in the selection. Resource IDs generated
by a graph projection are local to that projection. The CLI resolves paths in
the same projection used for the selection. Catalog copy IDs and explicitly
saved selection IDs persist independently. A selection carries safeguards and
incompleteness information for downstream review. It does not perform backup.
See [manual backup](../../README.md#manual-backup-and-restore) for the existing
explicit file workflow. Automatic copying and full archive integration are outside
this preview.

## Reproduce the fictional scenario

The [in-memory tests](../../tests/Strata.Core.Tests/DataRecognitionTests.cs) construct
fictional observations and evidence without scanning a machine. They cover an
unlisted game with a save under Cache, settings, modifications and logs, a profile
outside an editor installation, and a shared repository with conflicting IDE
associations. They also check unrelated lookalikes, stale data and explicit picks.
Inspect the tests and dependencies before running the targeted check described in
the [test guide](../../tests/README.md).

```powershell
dotnet test tests/Strata.Core.Tests --filter "FullyQualifiedName~Strata.Core.Tests.DataRecognitionTests"
```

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
Implement `ObservationScopes(installationId)` when CLI recognition needs saved
observations outside the installation. Return specific local paths, never a
whole volume. These scopes make observations available to detection without
establishing a relationship to the installation.
Implement `GlobalObservationScopes()` to provide bounded paths for detectors during
global discovery. Global index discovery streams saved rows, but scoped detector
projections retain at most 25,000 entries. Keep detector scopes narrow.
Return proposals with a type ID, display label, observed member IDs and evidence.
Use `Links` for candidate relationships from observed entities to the proposed
group. Supply the observed entity ID and relation kind for each link.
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
