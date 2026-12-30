---
name: recognition-study-method
description: Topology census method and observable features.
genre: reference
mode: DocumentMode
status: live
---

# Recognition study method

[Topology study](RecognitionTopology.md) records the observations and limitations.

## Method

The [recognition report tool](../../tools/RecognitionReport/Program.cs) selects explicit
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

The [study aggregator](../../tools/TopologyStudy/Program.cs) reads the private census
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
Git. See the [README](../guides/RecognitionReports.md#recognition-topology-report) for the authorized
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
