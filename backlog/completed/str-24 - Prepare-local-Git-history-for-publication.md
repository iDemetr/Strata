---
id: STR-24
title: Prepare local Git history for publication
status: Done
assignee:
  - '@codex-publish'
created_date: '2026-12-29T19:57:46Z'
updated_date: '2026-12-29T20:06:48Z'
field_updated_at:
  status: '2026-12-29T20:06:48.725Z'
  content: '2026-12-29T20:06:48.725Z'
labels:
  - repository
  - privacy
dependencies: []
type: chore
ordinal: 23000
workflow_history:
  - at: '2026-12-29T19:57:46Z'
    status: In Progress
  - at: '2026-12-29T20:06:48Z'
    from: In Progress
    status: Done
    checked: {ac: [1, 2, 3]}
---

## Acceptance Criteria
<!-- AC:BEGIN -->
- [x] #1 Verify a private pre-rewrite backup and preserve unrelated work.
- [x] #2 Remove local reports and profile paths across branches, the tag, index and publication tree.
- [x] #3 Test a fresh local clone and record publication limits without contacting a remote.
<!-- AC:END -->

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
Verified a private bundle, the original index and a 116-file working copy. Compared 24 rewritten commits, three branches and one tag. Excluded eight local dump paths and redacted absolute profile paths and commit emails. A fresh clone passed all 42 Core tests, CLI and x64 builds, the synthetic CLI smoke test, documentation checks and Git integrity checks. Included three portable Desktop profiles to fix NETSDK1198. Backlog doctor found no issues. No external publication. Original private data stays local.
<!-- SECTION:FINAL_SUMMARY:END -->
