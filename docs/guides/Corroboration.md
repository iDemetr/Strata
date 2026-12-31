---
name: corroboration
description: Offline corroboration.
genre: reference
mode: DocumentMode
status: live
---

# Offline corroboration

`index corroborate <index> <sources-json> [--registry]` compares explicitly supplied
source content with saved index observations. It never opens source labels,
installation paths or executables. Registry records are excluded unless
`--registry` is supplied. This flag permits evaluation of supplied records and
does not read the registry.

Use fictional data to prepare a JSON array, for example

```json
[
  {
    "Kind": "Registry",
    "SourcePath": "HKEY_CURRENT_USER\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\InkPad",
    "Content": "{\"DisplayName\":\"InkPad\",\"InstallLocation\":\"D:\\\\ExampleApps\\\\InkPad\"}",
    "ObservedUtc": "2026-01-02T12:00:00Z",
    "SourceLastWriteUtc": null
  }
]
```

```powershell
dotnet run --project src/Strata.Cli -- index corroborate "index.sqlite" "sources.json" --registry
```

Set ObservedUtc to the exact RefreshedUtc of the saved index. The example
timestamp is illustrative and will be invalidated if it differs from the refresh.
Input is limited to 8 MiB, 4096 sources and 1,048,576 characters per content
field. Unknown or duplicate JSON properties are rejected.

## Source formats

- `Registry` accepts a single uninstall key label under the supported
  HKEY_CURRENT_USER or HKEY_LOCAL_MACHINE Windows uninstall location. Content
  is a JSON object with `DisplayName`, `InstallLocation` and optional
  `DisplayVersion` using those exact names.
- `ApplicationManifest` accepts `AppxManifest.xml` XML with one direct
  `Package/Identity` element carrying a `Name` attribute and an optional
  `Publisher` attribute. Publisher distinguishes products with the same name when
  supplied. DTDs are prohibited.
  The manifest's directory is the candidate directory.
- `SteamManifest` accepts a `steamapps/appmanifest_<id>.acf` source. The
  quoted KeyValues `AppState` must provide matching `appid`, `name` and a
  single-folder `installdir`. The candidate is under `steamapps/common`.

For manifests, the source must be indexed with a matching last-write timestamp.
Stale source observations, missing timestamps, coverage issues and changed
timestamps prevent confirmation. Candidate directories must be within selected
roots and observed, with a current non-maintenance executable directly in the
directory or a configured binary subdirectory (by default `bin`).
The [maintenance rules](Plugins.md) used by discovery also apply here. Only
current executables in the same folder can form a maintenance pair. The
`sourceMaintenance` pattern can exclude additional filenames. A directory
containing only maintenance tools keeps its source claim with state `Incomplete`.
All executable observations remain available in the report.

Observation timestamps different from the index refresh or
in the future invalidate evidence, subject to the source checks. The report
retains separate source claims and flags conflicting observed product or
directory claims. Independent Appx or Steam copies at distinct manifest paths
do not conflict solely because they describe the same product. Competing claims
from the same source, or different products claiming the same directory, still
conflict. Up to eight conflicts are listed, followed by
`Additional conflicts omitted` when more exist.
Executable observations and coverage remain visible even
without a corroborated candidate.

An observed candidate is evidence for review. It does not establish installation
identity, ownership or permission to act. See [local search](Search.md) and the
[coverage contract](../specifications/CoverageSpecification.md).
