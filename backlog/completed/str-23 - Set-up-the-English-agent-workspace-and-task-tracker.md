---
id: STR-23
title: Set up the English agent workspace and task tracker
status: Done
assignee:
  - '@codex-env'
created_date: '2026-12-29T19:02:02Z'
updated_date: '2026-12-29T19:08:38Z'
field_updated_at:
  status: '2026-12-29T19:08:38.434Z'
  content: '2026-12-29T19:08:38.435Z'
labels:
  - tooling
  - docs
dependencies: []
references:
  - AGENTS.md
ordinal: 23000
workflow_history:
  - at: '2026-12-29T19:02:02Z'
    status: In Progress
  - at: '2026-12-29T19:08:38Z'
    from: In Progress
    status: Done
    checked: {ac: [1, 2, 3]}
---

## Acceptance Criteria
<!-- AC:BEGIN -->
- [x] #1 Preserve all original task IDs, outcomes and remaining work in a queryable tracker.
- [x] #2 Test ready filtering, revision conflicts and completion checks.
- [x] #3 Verify skill metadata, documentation checks, new-reader navigation, builds, tests and a synthetic CLI run.
<!-- AC:END -->

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
Migrated 22 IDs and statuses with their acceptance criteria or historical evidence. Verified ready filtering on a copy with 1000 extra issues, dependency release, stale and competing edits, unchecked completion rejection, local board HTTP 200 and doctor. A fresh reader located STR-21 and the CLI exercise. Validated three skills, tested documentation diagnostics on valid and broken samples, built CLI and x64, passed 42 Core tests, the Release scanner comparison and the synthetic CLI scenario. The WinUI window and the full system scan were outside this workspace change.
<!-- SECTION:FINAL_SUMMARY:END -->
