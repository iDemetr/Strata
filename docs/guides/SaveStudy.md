---
name: save-study
description: Measure save recognition against a separate historical reference.
genre: guide
mode: DocumentMode
status: live
---

# Save recognition study

Follow [COV-7](../specifications/CoverageSpecification.md#cov-7-compare-data-recognition-against-an-external-reference).
The [study tool](../../tools/SaveStudy/Program.cs) is a research utility. Runtime
recognition has no Ludusavi dependency. Keep inputs and results private.

## Run a controlled comparison

From the repository root, run the in-memory fictional check first.

```powershell
dotnet run --project tools/SaveStudy -- --self-test
```

Before the first run, create the repository's `docs/reports` directory if absent.
For an authorized study, supply an immutable SQLite index and a directory of
single-backup Ludusavi mappings. Use a new output directory under
`docs/reports` and record the source revision. The following paths are placeholders
for an isolated fictional study.

```powershell
dotnet run --project tools/SaveStudy -- --index C:\Fiction\index.sqlite --manifests C:\Fiction\mappings --output docs/reports/example-study --revision example
```

The tool completes discovery on the unchanged index before opening mappings.
It writes `fixed.ndjson` and then compares the output to the reference.
The separate replay uses reference paths and sizes without game labels or
unrelated neighbors. It cannot establish live discovery or false-positive rates.
Unsupported mapping layouts and conflicting reference sizes fail the study.
The tool rejects reparse points in input paths. Do not open archives or source
file contents for this comparison. Use only separately authorized inputs.

## Interpret results

Read `summary.json` for scope, index time, reference times, per-game counts and
coverage. Paths are deduplicated case-insensitively. A shared path counts once
globally and once per game. Full, partial and zero refer to each game's matched
fraction. Macro coverage is the unweighted mean of those fractions.
`fixedIndex` uses fresh indexed reference paths. `fixedSameSize` restricts them
to equal sizes. Replay includes all reference paths. Size agreement does not
establish content identity. Stale, unavailable and out-of-scope paths need separate
review.

Compare surfaced, save, progress and recommendation counts separately. Review
unmatched paths and extra candidates manually using permitted metadata. Extras
are unreviewed candidates, and reference overlap is not precision or ownership.
The summary samples up to 100 extras. Inspect `fixed.ndjson` for the full output.
Record limitations and any unresolved cases.

For two studies with the same reference, compare their summaries with a new
private output file under `docs/reports`.

```powershell
dotnet run --project tools/SaveStudy -- --diff docs/reports/before/summary.json docs/reports/after/summary.json docs/reports/changes.json
```

The diff records changed path findings. Compare the game coverage metrics in both
summaries as well. A changed reference or scope prevents direct comparison.
Never commit private reports.
