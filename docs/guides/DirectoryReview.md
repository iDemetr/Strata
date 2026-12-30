---
name: directoryreview
description: Directory review.
genre: reference
mode: DocumentMode
status: live
---

# Directory review

The directory review groups saved index entries for inspection. It never opens
paths recorded in the index or history. Keep the review file private because
it contains local paths and catalog choices.

## Build and query

Use an existing path index and, optionally, a history file. The examples use
fictional paths and should be tried only with disposable data in isolation.

```powershell
dotnet run --project src/Strata.Cli -- index review build "review.json" "index.sqlite" --history "history.json"
dotnet run --project src/Strata.Cli -- index review status "review.json"
dotnet run --project src/Strata.Cli -- index review owners "review.json"
dotnet run --project src/Strata.Cli -- index review query "review.json" "InkPad" --unresolved
dotnet run --project src/Strata.Cli -- index review query "review.json" "" --reason ExecutableHint
dotnet run --project src/Strata.Cli -- index review query "review.json" "" --reason IndexedPossibleProduct
dotnet run --project src/Strata.Cli -- index review query "review.json" "" --reason NestedExecutable
dotnet run --project src/Strata.Cli -- index review query "review.json" "" --installation <installation-id>
```

Omit `--history` to review the index without installation evidence. With
history, the latest successful snapshot supplies catalog choices and tentative
discovery observations. The index and history may have different capture
times. Check both timestamps before interpreting a match. Rebuild the review
after updating either input. A review does not refresh the index or history.

## Read the reasons

| Reason | Meaning |
| --- | --- |
| `InstallationScope` | The path is within a catalog copy's recorded installation directory. |
| `ExplicitFolder` | The catalog explicitly links this exact directory to a copy. |
| `FolderScope` | The path is beneath an explicitly linked directory. The choice applies to the recorded directory. |
| `TentativeInstallationScope` | Discovery suggested an installation here without a confirmed catalog identity. |
| `NameHint` | A path segment matches a product name. An archive or unrelated document tree can have the same name. |
| `Unknown` | No catalog scope supports this directory. |
| `Shared` | Multiple catalog copies explicitly link the same directory. |
| `Ambiguous` | Multiple scopes or uncertain identity evidence compete. |
| `ExecutableHint` | The directory contains an indexed executable filename. Its contents and purpose are unverified. |
| `IndexedProductCandidate` | Saved filenames and an independent marker support a product candidate. |
| `IndexedPossibleProduct` | Executable evidence suggests a possible product without establishing its identity. |
| `IndexedComponent` | The indexed executable evidence suggests a component or maintenance role. |
| `IndexedRecognitionUnresolved` | The indexed evidence cannot resolve a product role. |
| `IndexedRecognitionIncomplete`, `IndexedRecognitionStale` | Coverage or freshness limits interpretation of the indexed evidence. |
| `ExecutableManifestSidecar`, `ExecutableConfigSidecar` | An indexed `.exe.manifest` or `.exe.config` sits beside the executable with the exact same path prefix. |
| `ExecutableSidecarPair` | Both executable-specific sidecars were observed. Helpers can have the same pair. |
| `VersionSiblingExecutable` | Another version-shaped directory under the same parent and selected root contains the same executable filename. This suggests a release relationship for review. |
| `MaintenanceOnly` | The executable roles are maintenance or possible components, with at least one maintenance role. |
| `TechnicalContext` | A directory segment suggests SDKs, modules, assets, shared tools or another technical location. Managed sidecars alone cannot promote a product here. |
| `ManagedStemMismatch` | A managed bundle exists, but its executable stem differs from the folder name. |
| `ManagedEntryPointSidecars` | Matching assembly and runtime configuration filenames were indexed. Their contents remain unverified. |
| `NestedExecutable` | An executable occurs below a recorded installation directory. It may be a component or another product. |
| `AmbiguousExecutable` | Multiple executable filenames occur in the directory. |
| `Stale`, `StaleEvidence` | The directory or executable evidence was retained from an earlier observation. |
| `CoverageIssue`, `Unobserved` | A coverage issue affects this path, or the issue location has no observed directory entry. |
| `ScopeNotIndexed` | A recorded scope has no directory entry in this index, possibly because it lies outside the selected roots. |
| `ExecutableNotIndexed`, `ExecutableNotRecorded` | The catalog's selected executable is absent from the index or the snapshot lacks a usable executable path. |

`--unresolved` selects unknown, tentative, competing, shared, stale and
coverage-limited entries, including nested or competing executable hints.
`--reason` narrows the results to a reason. The installation filter accepts
an ID from `owners`, including a tentative observation ID. Scope matches
describe paths and explicit choices. They do not prove ownership or authorize
cleanup. An unindexed linked folder can still appear in the owner's recorded
scopes without a claim that the folder exists.

Indexed recognition uses saved filenames and directory relationships. It can
surface deeply nested candidates beyond the bounded collection discovery scan.
Its reasons and executable roles are hypotheses for review. A candidate does
not become a confirmed catalog copy or acquire ownership through recognition.

Maintenance evidence uses the surrounding executable names. A named uninstall
entry requires a matching peer in the same folder. A matching setup and
uninstall pair supports maintenance classification. A portable root and its
same-named architecture copy remain separate hypotheses.

Use `--reason IndexedProductCandidate`, `--reason IndexedPossibleProduct` or
`--reason IndexedComponent` with `index review query` to inspect each level.
For example, query saved review evidence with
`index review query "review.json" "" --reason TechnicalContext`.
This reason describes a directory segment, independent of catalog membership.
Pass `--history` when building the review to include catalog IDs and explicit
folder links. A technical-context hint does not link a folder to a catalog copy.
`IndexedRecognitionUnresolved` identifies cases without a resolved role.
Review the listed executable roles and reasons alongside coverage and freshness.
An independent game or uninstall marker can support a product candidate when
the other evidence is coherent. A matching managed assembly and runtime
configuration can also corroborate an entry point when the executable stem
matches the folder name exactly and the path has no technical directory
segment. SDK, module, asset and shared directories can contain matching
bundles for helpers or tools. Such bundles remain hypotheses. Independent
game or installation markers retain their own evidence. A technical
directory name alone does not suppress other native candidates. Discovery
and indexed recognition apply the same managed promotion rule. Executable-specific
sidecars and version-shaped siblings remain weak evidence. They never establish
ownership or independently select a main executable. A filename match alone can still be a possible
product, including at a depth where collection discovery stops. Indexed
recognition examines directories within the saved index coverage, so omitted,
inaccessible or stale subtrees remain uncertain. Discovery also limits descent
through ordinary containers and stops at anchored products. Neither approach
verifies executable contents or establishes ownership.
