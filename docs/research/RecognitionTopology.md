---
name: recognition-topology
description: Topology study methods, observations and limitations.
genre: reference
mode: DocumentMode
status: live
---

# Recognition topology

The [recognition decision specification](../specifications/RecognitionSpecification.md) records
the agreed behavior and acceptance cases for future implementation.

## Scope and evidence

This study examines how a product directory relates to collection roots,
containers, executable locations and supporting files. A path shape describes
a layout. It cannot establish a publisher, installation, ownership or permission
to remove data. The study uses one selected machine and a bounded census of
authorized software and game roots. Its results cannot establish population
accuracy.

The [archived topology notes](../archive/notes/TopologyTemplates.md) offer hypotheses.
The archived path and installation notes contain environment examples and partial
listings, including omissions. The archived reports contain classifications from
older code, without the complete original file observations or independent labels.
They are useful for generating hypotheses, not for estimating precision or recall.

## Method

See the [study method](RecognitionMethod.md) for collection boundaries, commands and observable features.

## Hypotheses from the archive

The letters below retain the archived identifiers. The example counts count
bullet lines in the archive and describe the notes only. They are not independent
installations. Pattern G includes two additional split-package example lines.

| Pattern | Example lines | Structural hypothesis and counterexample |
| --- | ---: | --- |
| A · vendor / product | 5 | A container with multiple product children is plausible. A suite's component tree has the same shape. |
| B · vendor / product / release | 3 | A version-like terminal segment may identify a release. A numeric cache or build ID can look identical. |
| C · product / release / component | 5 | A version-like middle segment followed by a component is plausible. The path alone cannot distinguish the product from a vendor. |
| D · vendor / release / product | 3 | A version-like parent and executable-bearing child fit this shape. It can also be a product with versioned components. |
| E · mixed container | 3 | This describes uncertain segment roles. It overlaps C, D and F and needs independent evidence. |
| F · vendor / product / component | 6 | A nested executable or support subtree may belong to a product. A nested independent product is a counterexample. |
| G · package identity | 5 | A structured package directory can encode identity and resource splits. Split directories must not count as separate products. |
| K · game container | 5 | A game library can contain another game directory. A launcher, mod or archive can have the same nesting. |
| L · root product | 7 | A direct executable supports a root product hypothesis. A standalone helper can look the same. |
| M · system or vendor container | 6 | No unique product evidence is visible at this level. A shared runtime can still contain executables. |
| N · temporary or maintenance | 3 | Cache and installer names suggest non-product roles. Names alone cannot exclude a real product. |

A, F and K are not mutually exclusive. B, C and D require a semantic assignment
of segment roles. G needs a package identity parser and split handling. M and N
are contextual cautions rather than positive product layouts. The current
collector's version and system flags are proxies, not these semantic labels.

## Observed topology

One partial census of nine selected software and game roots recorded 3,442
directory rows at depths 1–3. There were 3,423 observed rows, 13 personal
exclusions, 3 reparse exclusions and 3 access failures. The depth totals were
238, 883 and 2,321 respectively. These counts include exclusions. The local
study and aggregate JSON are kept in the ignored reports directory.

| Direct executable evidence | Depth 1 | Depth 2 | Depth 3 | Total observed |
| --- | ---: | ---: | ---: | ---: |
| No EXE | 105 | 737 | 2,198 | 3,040 |
| Utility only | 5 | 12 | 14 | 31 |
| One non-utility EXE | 67 | 67 | 50 | 184 |
| Multiple non-utility EXEs | 60 | 58 | 50 | 168 |
| Observed | 237 | 874 | 2,312 | 3,423 |

The depth totals above include excluded rows, whereas the table counts only
observed rows. A non-utility EXE is an unexcluded filename, not a confirmed
launch target. At observed directories, 88 segments were version-like, 1
GUID-like, 15 system-like and 136 maintenance-like. These flags overlap and
cannot be added. Bin and architecture directories were present in 61 and 25
observed rows respectively. A recognized game marker appeared in 53 rows.

Discovery returned 237 entries and 111 products, comprising 31 Installed and
80 FolderRunnable. All product paths were at depth 1 in this census. The main
executable was direct in 95, in bin in 5, and unresolved in 11. A product can
be retained with an independent installation marker and unresolved executable
choice. Three product names were maintenance-like, demonstrating why name
substrings alone cannot exclude products.

| Direct EXE directory | Product path | Entry without product | No discovery entry |
| --- | ---: | ---: | ---: |
| Any EXE | 108 | 24 | 251 |
| One non-utility EXE | 66 | 1 | 117 |
| Multiple non-utility EXEs | 42 | 18 | 108 |
| Utility only | 0 | 5 | 26 |

The 108 direct-EXE product paths differ from the 111 total products because
three products had no direct EXE. The 251 directories with EXEs but no
discovery entry were at depths 2 (137) and 3 (114). Of these, 26 were
utility-only. Of the 225 with non-utility EXEs, 71 were below a discovered
product and 154 were outside all discovered product paths. Neither group is
a count of missed products. Some are components, SDK tools or nested
independent products.

| Evidence among the 154 outside-product directories | Count |
| --- | ---: |
| Name match, game marker or uninstaller marker | 37 |
| At least two of these markers | 9 |
| Direct name match | 32 |
| Game marker | 5 |
| Uninstaller marker | 10 |
| Version-like name | 8 |
| Maintenance-like name | 7 |
| System-like name | 3 |

The marker counts overlap. Review the nine directories with multiple markers
first, then the remaining name matches. Check whether they represent independent
products or components of an unrecognized suite. The 71 directories below
product paths include 11 with at least one of the three markers. Review these
as possible components before adding products. The study has no independent
ground truth, so it cannot estimate missed installations, precision or recall.

The census supports a flat product hypothesis and some bin-based launch
locations. It does not show that all products are flat. The root selection,
depth limit, access failures and discovery's candidate source influence this
result. It also cannot distinguish vendor containers from product containers
using segment names alone. Review deeper evidence before assigning A–F labels.

## Validation and counterexamples

Use independent fictional labels before running discovery. Include flat products,
executables in bin and architecture directories, several products under a
publisher, multiple competing EXEs, maintenance-only directories, archives,
extensions and disconnected roots. The
[challenge tests](../../tests/Strata.Core.Tests/DiscoveryChallengeTests.cs) and
[comparison tests](../../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs)
exercise these cases. Run them in Release.

```powershell
dotnet test tests/Strata.Core.Tests -c Release --filter "FullyQualifiedName~DiscoveryChallengeTests|FullyQualifiedName~DiscoveryComparisonTests" --logger "console;verbosity=detailed"
```

The challenge has eight positive and eight negative folders. Check exact product
paths, unresolved main executable selection, and the distinction between an
insufficient candidate and an included product. This checks the specified
synthetic cases. It does not establish real-world accuracy.

## Recommendations

1. Preserve raw evidence separately from segment-role hypotheses. Represent
   unknown roles and competing interpretations explicitly.
2. Use executable placement and independent markers together. Keep updater,
   uninstaller and support components separate from the main executable.
3. Treat version and package identifiers as possible structure. Require additional
   evidence before grouping releases or package splits into one installation.
4. Evaluate both positive and negative cases across independently labeled
   collections. Report precision and recall only when the label set and
   observation boundary are known. Include inaccessible and skipped directories.
5. Keep shared or uncertain ownership unresolved. Never use a topology match to
   authorize cleanup.


See [Recognition in CORE](../architecture/Recognition.md) for implementation behavior.
