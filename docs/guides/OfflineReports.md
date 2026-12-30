---
name: offlinereports
description: Offline product data and continuity.
genre: reference
mode: DocumentMode
status: live
---

# Offline product data and continuity

These reports read a saved index and explicitly supplied JSON. They do not open
indexed paths, inspect live installations, start monitoring or perform filesystem
changes. Keep the index, input files and output private. Paths and evidence can
identify local users and programs.

Use the fictional examples only with a disposable index in an isolated
environment. Replace the example paths and timestamps with values from that
index when preparing a fixture.

## Product data

The product data command requires a saved SQLite index. It reads the database
offline and does not probe the selected path.

```powershell
dotnet run --project src/Strata.Cli -- index data "index.sqlite" "D:\ExampleData\InkPad\slot.sav" "evidence.json"
```

The path selects a saved file or directory. The report separates role hypotheses
from ownership, usage and provenance. Containment describes location only.
Multiple installations and conflicting claims remain separate. A role or a
user assertion does not authorize removal.

The evidence file is an object containing installations, links and optional
rules. This fictional example assumes the executable's size and modification
time match the saved index. Use the actual saved values when preparing a
fixture.

```json
{
  "installations": [
    {
      "id": "inkpad-1",
      "productId": "inkpad",
      "executable": "D:\\ExampleApps\\InkPad\\InkPad.exe",
      "sizeBytes": 12,
      "lastWriteUtc": "2026-01-01T00:00:00Z"
    }
  ],
  "links": [
    {
      "path": "D:\\ExampleData\\InkPad\\slot.sav",
      "installationId": "inkpad-1",
      "kind": "Usage",
      "source": "UserAssertion",
      "observedUtc": "2026-01-01T00:00:00Z",
      "scope": "D:\\ExampleData\\InkPad",
      "status": "Asserted"
    }
  ]
}
```

Links can describe `Ownership`, `Usage` or `Provenance`. Optional rules
describe a scoped role hypothesis. For example, a rule in the `rules` array
can identify a candidate reproducible resource.

```json
{
  "installationId": "inkpad-1",
  "scope": "D:\\ExampleData\\InkPad\\Assets",
  "extension": ".pak",
  "role": "ReproducibleResource",
  "source": "Manifest",
  "observedUtc": "2026-01-01T00:00:00Z",
  "sourcePath": "D:\\ExampleApps\\InkPad\\manifest.json",
  "sourceSizeBytes": 40,
  "sourceLastWriteUtc": "2026-01-01T00:00:00Z"
}
```

Use the source path, size and modification time together when binding a rule
to a saved source. A changed, missing or stale source or installation prevents
the rule from becoming an active role hypothesis. A source without a binding
remains unverified. A reproducible resource label never authorizes removal.
Input is limited to 1 MiB, 256 installations, 2,048 links and 1,024 rules.

The report compares installation binding with saved executable metadata. A
matching path and metadata cannot establish that the live installation is the
same copy. Unverified or conflicting evidence remains uncertain.

See [storage semantics](../specifications/StorageSemantics.md) for the distinction between these
relationships and [coverage](../specifications/CoverageSpecification.md) for the limits of a listing.

## Continuity

```powershell
dotnet run --project src/Strata.Cli -- index continuity "index.sqlite" "D:\ExampleData\InkPad" "observations.json"
```

The report projects supplied observations onto the saved index in memory.
It does not write the projection back. An observed listing can update the
current view while a previous event gap remains unobserved. Failed access
preserves prior observations as stale. A configured journal does not establish
continuous monitoring.
See [COV-6](../specifications/CoverageSpecification.md#cov-6-history-and-reconciliation) for the
reconciliation contract.

The observations file supplies a time bound and an ordered array. For example

```json
{
  "throughUtc": "2026-01-03T00:00:00Z",
  "observations": [
    {
      "scope": "D:\\ExampleData\\InkPad",
      "sourceId": "fictional-volume",
      "observedUtc": "2026-01-02T00:00:00Z",
      "kind": "unavailable"
    }
  ]
}
```

Observation times must be at or after the saved index refresh and remain ordered
through `throughUtc`. Every observation must use the exact requested directory
as its scope. The scope must be within a selected root and cannot cross another
selected root or volume mount.
Select a directory. A known file is invalid. The CLI omits other roots and
volume topology from its projection. The observations file is limited to 4 MiB.
For an index with volume topology, `sourceId` must match the indexed volume
identity. Otherwise it identifies the supplied source consistently for that scope.

Supported kinds are `unavailable`, `unassessed`, `listing`, `changesLost`,
`monitoring` and `changesCollected`. A listing supplies a complete recursive
`entries` array including the scope directory and all parents of its entries.
For example, the following observation lists an empty directory in the
fictional projection.

```json
{
  "scope": "D:\\ExampleData\\InkPad",
  "sourceId": "fictional-volume",
  "observedUtc": "2026-01-03T00:00:00Z",
  "kind": "listing",
  "entries": [
    { "path": "D:\\ExampleData\\InkPad", "isDirectory": true }
  ]
}
```

`monitoring` and `changesCollected` require `sinceUtc` to attest a complete
interval through `observedUtc`. A later starting time leaves a gap.
`monitoring` attests complete delivery with zero events during that interval.
It is not a heartbeat. Use it only when the interval is actually covered.
`changesCollected` also supplies `changes` in the
[explicit change format](IndexChanges.md) and requires a reconciled scope.
Starting monitoring alone cannot fill a prior gap. Silence without an interval
attestation leaves continuity unassessed, including the trailing interval
through `throughUtc`.
The projection contains saved and supplied observations, not live disk state.
Scope states and gaps describe the supplied history. They cannot reconstruct
missing events or prove an uninstall.

See [explicit changes](IndexChanges.md) and [the selective journal](IndexJournal.md)
for the separate commands that update a saved index.
