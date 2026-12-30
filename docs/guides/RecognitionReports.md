---
name: recognitionreports
description: Recognition topology report.
genre: reference
mode: DocumentMode
status: live
---

# Recognition topology report

Run commands from the repository root. Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) before verification.

See the [report tool guide](../../tools/RecognitionReport/README.md) for scope and output details.

Refresh the local report with the standard program locations when a real
recognition check is authorized. The command performs a read-only scan of
program locations and writes private report files.

```powershell
dotnet run --project tools/RecognitionReport -- --standard
Start-Process .\docs\reports\latest.html
```

For selected program or game collections, repeat `--root` as needed.

```powershell
dotnet run --project tools/RecognitionReport -- --root "D:\Apps" --root "E:\Games"
```

The standard selection uses Program Files locations and existing conventional
game/program collections on fixed volumes. Select only authorized program
roots. Personal folders, profile roots and directory redirects are excluded.
The tool does not launch discovered files.

`docs/reports/latest.html` shows the latest recorded attempt. Check its
completeness and issues before interpreting the results.
`docs/reports/latest-complete.html` retains the most recent complete report
when one exists. Exit code 0 indicates a complete run, 1 indicates a partial
run or runtime failure, and 2 indicates invalid arguments.

Each dated run is stored under `docs/reports/runs/<UTC-id>/` as
`report.html`, `report.md`, `report.json` and `topology.jsonl`.
These files are private and ignored by Git. See
[recognition topology](../research/RecognitionTopology.md) for the evidence model and
limitations. The [recognition specification](../specifications/RecognitionSpecification.md)
records the agreed cases, and the [engineering plan](../plans/RecognitionPlan.md)
links their planned implementation. Archived research remains reference material.

To refresh both the report and its private topology study, run this PowerShell
block from the repository root. A partial scan can publish a new latest report
with exit code 1. The block checks that a new report was published before
starting the study, so a failed scan cannot silently reuse the previous run.

```powershell
$latest = "docs/reports/latest.html"
$before = if (Test-Path $latest) { Get-Content $latest -TotalCount 1 } else { "" }
dotnet run --project tools/RecognitionReport -- --standard
$scanCode = $LASTEXITCODE
$after = if (Test-Path $latest) { Get-Content $latest -TotalCount 1 } else { "" }
if ($scanCode -notin 0, 1 -or !$after -or $before -eq $after) {
    throw "No new report was published. Study was not started."
}
if ($scanCode -eq 1) { Write-Warning "The new report is partial. Review its issues." }
dotnet run --project tools/TopologyStudy -- --latest
if ($LASTEXITCODE -ne 0) { throw "Topology study failed. Existing notes were preserved." }
Start-Process $latest
```

The study uses the latest published run and creates
`docs/reports/study/<UTC-id>.json`, `<UTC-id>.md` and
`<UTC-id>-review.md` locally. Existing files are preserved, including manual
review notes. A new run gets a separate review queue. Carry forward relevant
notes explicitly when comparing runs. Study errors return exit code 1.

## Compare recognition runs

Capture the baseline ID before starting a new scan. Keep the assessment and
review notes private. After publishing the new run, compare it with the
baseline using the ID captured earlier.

```powershell
$header = Get-Content docs/reports/latest.html -TotalCount 1
if ($header -notmatch '^<!-- StrataRecognitionReport:v1 run=(\d{8}T\d{9}Z-[a-f0-9]{8}) -->$') {
    throw "Invalid baseline pointer."
}
$beforeId = $Matches[1]
$baseline = Get-Content -Raw "docs/reports/runs/$beforeId/report.json" | ConvertFrom-Json
if (-not (Test-Path "docs/reports/study/$beforeId-assessment.json")) {
    throw "Complete the private baseline assessment first."
}
$rootArgs = @($baseline.roots | ForEach-Object { "--root"; $_.path })
dotnet run --project tools/RecognitionReport -- @rootArgs
$scanCode = $LASTEXITCODE
$afterHeader = Get-Content docs/reports/latest.html -TotalCount 1
if ($scanCode -notin 0, 1 -or $afterHeader -eq $header) {
    throw "No new report was published."
}
if ($scanCode -eq 1) { Write-Warning "The new run is partial." }
dotnet run --project tools/TopologyStudy -- --latest
if ($LASTEXITCODE -ne 0) { throw "Study failed." }
dotnet run --project tools/RecognitionCompare -- --before $beforeId --latest
if ($LASTEXITCODE -ne 0) { throw "Comparison failed." }
Start-Process docs/reports/comparison.html
```

The example reuses exactly the baseline roots. Their origins become explicit
in the new run, which the comparison records. Review access issues and coverage
before interpreting changes. A missing entry in a partial run does not establish
removal. After changing manual labels, rerun the comparison command to
reevaluate them. See the [comparison guide](../../tools/RecognitionCompare/README.md).