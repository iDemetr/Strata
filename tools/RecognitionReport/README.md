---
name: recognitionreport
description: Recognition report.
genre: reference
mode: DocumentMode
status: live
---

# Recognition report

See the [recognition report guide](../../docs/guides/RecognitionReports.md) and the [safety invariant](../../AGENTS.md#mandatory-safety-invariant).

Run this tool explicitly from the repository root with .NET 10 on Windows.

    dotnet run --project tools/RecognitionReport -- --self-test
    dotnet run --project tools/RecognitionReport -- --standard
    dotnet run --project tools/RecognitionReport -- --standard --root D:\Games --root E:\Programs

Use --root without --standard to select only the specified program collections.
Use --output <directory> for a separate private report directory. Output must
not overlap a scanned root. No background task is installed.

## Scope and safety

The standard selection checks Program Files, Program Files (x86), and specific
program and game directory names on ready fixed volumes. It does not recursively
search volumes for collections. Explicit roots can cover other installations.
Whole volumes, profile trees, personal directory names and reparse-point roots
are rejected. A conservative preflight skips a root if it could enter a personal
directory. Access failures are recorded. The tool does not change permissions,
run discovered files or read their contents. CORE performs its bounded browse.
The separate topology census records names and file counts up to three directory
levels, without following reparse points or entering named personal directories.

## Reports

The default private destination is docs/reports. Open latest.html for the most
recent attempt, including a partial attempt. latest-complete.html points to the
last complete run when one exists. Each attempt also has an immutable directory
under runs with report.html, report.md, report.json and topology.jsonl. Reports
contain local paths and software inventories. Keep them private and out of Git.
The tool checks Git ignore rules and tracked files for repository destinations.
An existing unmarked output directory is refused.

A complete run exits 0. A partial run exits 1 and never replaces the last
complete report. Invalid arguments exit 2. A publication failure also exits 1.
A partial run cannot establish disappearance. Changes are compared only with
the last complete run having the same selected roots and origins. A different
CORE build is identified in the comparison. Classification and executable
selection remain heuristic.

## Reading the data

report.json contains the selected roots and origins, CORE build identifier,
entries, evidence, components, artifacts, read issues, metrics and changes.
The HTML table can be filtered by path or evidence. topology.jsonl contains
one record per observed directory, including excluded personal/reparse entries
and access failures where observable. A null status means CORE did not return
an entry for that directory. The topology counters describe direct files;
name and utility flags are independent heuristics. Parent child counts are
directory counts at the same level. Depth is relative to each selected root.

Timing covers CORE browse and topology separately. Allocations are process-wide
managed allocations for the run, and peak working set is the process lifetime
peak. They are diagnostic measurements, not fixed performance thresholds.