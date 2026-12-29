---
id: STR-09
title: Explain folder roles and potential owners
status: Done
assignee: []
created_date: '2026-12-29T19:01:57Z'
labels:
  - detection
  - ownership
dependencies:
  - STR-08
references:
  - src/Strata.Core/Logic/Detectors/FolderInspector.cs
ordinal: 9000
workflow_history:
  - at: '2026-12-29T19:01:58Z'
    status: Done
---

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
The inspect command accepts an explicit library and reports possible roles and owners. Verified 18 tests and a CLI run with two same-named programs. STR-03 added automatic discovery.
<!-- SECTION:FINAL_SUMMARY:END -->
