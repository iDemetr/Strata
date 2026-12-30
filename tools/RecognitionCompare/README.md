---
name: recognitioncompare
description: Recognition comparison.
genre: reference
mode: DocumentMode
status: live
---

# Recognition comparison

See the [recognition report guide](../../docs/guides/RecognitionReports.md) and the [safety invariant](../../AGENTS.md#mandatory-safety-invariant).

Run from the repository root after a new recognition report has been published.
The baseline must have a private assessment at
`docs/reports/study/<baseline-run-id>-assessment.json`. The current
`latest.html` pointer selects the after run.

```powershell
dotnet run --project tools/RecognitionCompare -- --before $beforeId --latest
```

Set `$beforeId` to the baseline run ID before running the command. The tool
writes `docs/reports/comparison.html` and `comparison.json`. These files contain
local paths and remain ignored by Git. It refuses to overwrite files without its
own output marker. It never writes to the source runs or assessment.

The assessment uses schema version 1 with a matching `runId` and `entries`.
Each entry has a rank, path, priority, decision, confidence, expected product
path, relative topology, evidence, reason, alternative, uncertainty and optional
source evidence. Decisions are product, component, release, package or unknown.
Edit the private assessment after review and rerun the comparison to reevaluate.
Unknown decisions remain unresolved. False positives and misses describe the
reviewed rows only, not the accuracy of the entire machine.

Partial runs cannot establish removal. The comparison exposes root and origin
changes, coverage, issues and timing alongside classification differences.
Review these before attributing changes to CORE. Source hashes are included in
the machine output.

When available, the tool also reads the private baseline `-exe-review-v2.json`
and a matching `<before-run>-<after-run>-exe-comparison.json` from the study
directory. The older review is not used. A comparison
with different run IDs is not used. These files contain independent hypotheses
and may be revised after review. Preserve the original notes and rerun the
comparison after producing a revised matching file.

The HTML links each reviewed directory to its executable hypotheses and
independent review. Multi-executable cases are shown first. Baseline reports
did not record per-executable roles, groups or uncertainty. Fields absent in
the baseline do not contribute to the changed-entry count. Legacy ambiguity
also covered insufficient evidence. Current ambiguity means multiple viable
launch targets. Use the separate uncertainty field to distinguish missing
evidence and competing roles. Compare previous main paths against the current
launch candidates before interpreting a cleared main.
The matching <before-run>-<after-run>-main-review.json is also included when present. Its judgments are independent hypotheses, not launch instructions.
