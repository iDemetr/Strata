---
id: STR-08
title: Distinguish unknown and ambiguous results
status: Done
assignee: []
created_date: '2026-12-29T19:01:57Z'
labels:
  - detection
dependencies: []
references:
  - src/Strata.Core/Logic/Detectors/DetectionEngine.cs
ordinal: 8000
workflow_history:
  - at: '2026-12-29T19:01:57Z'
    status: Done
---

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
DetectionEngine.Explain returns the outcome and all detectors above threshold. Five xUnit tests passed. The scanner continued to use Evaluate.
<!-- SECTION:FINAL_SUMMARY:END -->
