# Recognition topology

The [recognition decision specification](RecognitionSpecification.md) records
the agreed behavior and acceptance cases for future implementation.

## Scope and evidence

This study examines how a product directory relates to collection roots,
containers, executable locations and supporting files. A path shape describes
a layout. It cannot establish a publisher, installation, ownership or permission
to remove data. The study uses one selected machine and a bounded census of
authorized software and game roots. Its results cannot establish population
accuracy.

The [archived topology notes](archive/notes/TopologyTemplates.md) offer hypotheses.
The archived path and installation notes contain environment examples and partial
listings, including omissions. The archived reports contain classifications from
older code, without the complete original file observations or independent labels.
They are useful for generating hypotheses, not for estimating precision or recall.

## Method

The [recognition report tool](../tools/RecognitionReport/Program.cs) selects explicit
or standard software roots. Its topology collector records directories at depths
one through three, relative to each selected root. It skips personal directories
and reparse points, and records access failures. It observes names and file
extensions without opening executable contents or launching programs. Review the
root selection before running it.

The report contains separate discovery entries and topology rows. Discovery
can use a different traversal boundary, so a product may have no corresponding
topology row. Count products by their directory keys in the discovered library.
Count rows by unique path, and report exclusions separately. A root can overlap
another root and duplicate rows must be checked before interpreting totals.
A selected root is not necessarily a vendor directory.

The [study aggregator](../tools/TopologyStudy/Program.cs) reads the private census
and emits only aggregate counts. It does not scan the filesystem. Use the report
and topology files from the same run. Retain the completeness flag and access issues when interpreting a partial run.

```powershell
dotnet run --project tools/TopologyStudy -c Release -- <report.json> <topology.jsonl>
```

To generate the aggregate JSON, summary and manual-review queue for the
published latest run, use this command from the repository root.

```powershell
dotnet run --project tools/TopologyStudy -c Release -- --latest
```

The command follows the `docs/reports/latest.html` publication marker and
checks the matching report ID. It accepts a partial run and preserves its
limitations. It writes `<run-id>.json`, `<run-id>.md` and
`<run-id>-review.md` under `docs/reports/study/`. Git must confirm each
target is ignored and untracked. Directory redirects are rejected.
Existing files are preserved, including manual review notes. A new run gets
a new queue; annotations are not transferred automatically. Exit code 0
means the study completed or existing outputs were preserved. Exit code 1
means the input or output could not be processed. The command does not
scan program roots again.

For an aggregate-only view, the two-argument command above prints counts
without writing files.
The two arguments are local files from the private report run. Keep both outside
Git. See the [README](../README.md#recognition-topology-report) for the authorized
report workflow. Routine tests do not require a real scan.

### Observable features

| Feature | Operational definition | Limit |
| --- | --- | --- |
| Depth | Number of directory segments below the selected root | Changes when the selected root changes |
| Direct executable | An EXE name in the directory | May be a helper or maintenance tool |
| Utility | EXE name ending in a recognized setup, update, uninstall or similar pattern | A legitimate product name can end in the same suffix |
| Name match | Folder and non-utility EXE stem agree after removing non-alphanumeric characters and folding case | Renamed executables and suites can fail this check |
| Bin / architecture | Immediate bin or architecture directory exists | Presence alone says nothing about a launchable product |
| Version-like | A numeric segment with separators, optionally prefixed by v | A number can be a product name; suffixes can be missed |
| GUID-like | Segment parses as a GUID after trimming braces | Can describe a package, cache or temporary directory |
| System-like | Segment belongs to a small list of common system or shared names | A name is not proof of shared ownership |
| Maintenance-like | Segment contains an install, update, cache, log, temp or repair term | Substrings can collide with product names |
| Game marker | A recognized runtime DLL or shipping executable name is present | Not proof of a game installation |
| Uninstaller | An EXE name begins with an uninstall marker | Suggests installation, but may be copied or stale |

The aggregator's executable-location classes are direct, bin, bin/architecture,
other and unresolved. It reports nonexclusive structural proxies separately.
The census is not a labeled evaluation set. No ratio of recognized directories to
all directories measures precision or recall.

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
[challenge tests](../tests/Strata.Core.Tests/DiscoveryChallengeTests.cs) and
[comparison tests](../tests/Strata.Core.Tests/DiscoveryComparisonTests.cs)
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

## Structural hypotheses in CORE

The collection source examines a bounded number of levels and conventional
launch locations. It probes immediate children of an anchored top-level
folder because a suite can contain independent products. It does not recursively
promote arbitrary descendants of an anchored product. Known collection containers
may extend the bounded traversal. Reparse points and personal or maintenance
subtrees are excluded. Strict discovery still fails on unreadable locations,
while browsing records access issues.

An executable name matching its folder is one signal. It cannot distinguish an
independent application from a component by itself. A nested candidate without
independent game, uninstaller or managed sidecar evidence remains unresolved.
An executable-bearing ancestor adds a competing component hypothesis. A matching
nested executable with independent evidence can be a product candidate. These are inferences,
and an uninstaller does not prove installation.

Each executable retains a path, a proposed role, a stem-based group and reasons.
A matching stem does not suppress other possible launch targets. Multiple
targets leave the main executable unselected. Discovery distinguishes
insufficient evidence, competing roles and multiple launch targets.
For nested directories with distinct executable stems, a possible collection
retains the individual hypotheses without becoming one product. The group is
a hint, not a persistent identity or permission to launch. Version-shaped directories are
associated as possible releases of their parent and their targets remain
separate. Package manifests identify a package candidate without establishing
its contained product or module identities. Filename and directory evidence
cannot establish ownership. CORE does not inspect PE metadata or the registry
for these decisions.

The discovery library keeps directory keys for compatibility. Product
hypotheses retain distinct executable entry points within that directory.
Matching managed sidecar filenames can corroborate an entry point, while
maintenance and support names remain separate hypotheses. Sidecars do not
establish product ownership or prove that two entry points belong together.

Catalog IDs can represent separate copies in the same folder when their
registered executable targets differ. An explicitly added alternate stays
with its selected ID. History records the selected target for each confirmed
catalog copy. A replacement at the same path does not inherit the previous
copy's settings. Ambiguous discovery alone does not establish an installation
signature or authorize actions.

## Contextual maintenance recognition

Recognition compares executable names with nearby candidates in the same folder.
Bare uninstall spellings remain maintenance. A named uninstall entry requires
a matching peer to be classified as maintenance. A product whose own name
contains the word is retained as a candidate. An unmatched named uninstall
entry remains uncertain.

Portable folder suffixes and version segments can support a root stem match.
An architecture copy with the same executable name is retained as a component
hypothesis when the root copy is present. Neither the name nor the pair
establishes ownership. Explicit catalog choices remain separate.
