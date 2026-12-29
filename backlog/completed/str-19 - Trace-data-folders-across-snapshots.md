---
id: STR-19
title: Trace data folders across snapshots
status: Done
assignee: []
created_date: '2026-12-29T19:02:01Z'
labels:
  - history
  - ownership
dependencies:
  - STR-10
  - STR-09
references:
  - tests/Strata.Core.Tests/HistoryTests.cs
ordinal: 19000
workflow_history:
  - at: '2026-12-29T19:02:01Z'
    status: Done
---

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
Trace reports name matches in the latest and earlier snapshots and when each was last seen. Verified a returning app, a rename preserving an alias and a read that leaves history intact. Paths alone cannot prove a move.
<!-- SECTION:FINAL_SUMMARY:END -->
