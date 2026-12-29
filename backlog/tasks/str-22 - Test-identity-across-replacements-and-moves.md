---
id: STR-22
title: Test identity across replacements and moves
status: To Do
assignee: []
created_date: '2026-12-29T19:02:02Z'
updated_date: '2026-12-29T19:07:43Z'
field_updated_at:
  content: '2026-12-29T19:07:43.438Z'
labels:
  - next
  - history
dependencies:
  - STR-10
  - STR-19
references:
  - src/Strata.Core/History/CollectionHistory.cs
  - tests/Strata.Core.Tests/HistoryTests.cs
priority: high
ordinal: 22000
workflow_history:
  - at: '2026-12-29T19:02:02Z'
    status: To Do
---

## Description

<!-- SECTION:DESCRIPTION:BEGIN -->
The current history compares case-insensitive paths. A different program installed at the same path looks unchanged. Moving a program looks like a disappearance and an addition. Check that unavailable roots still preserve the last successful observation.
<!-- SECTION:DESCRIPTION:END -->

## Acceptance Criteria
<!-- AC:BEGIN -->
- [ ] #1 Persist additional product evidence to distinguish a replacement at the same path from a move.
- [ ] #2 Keep conflicting evidence ambiguous and verify both outcomes.
<!-- AC:END -->
