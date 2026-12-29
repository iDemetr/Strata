---
id: STR-21
title: Extend the scanner comparison fixtures
status: To Do
assignee: []
created_date: '2026-12-29T19:02:02Z'
updated_date: '2026-12-29T19:07:43Z'
field_updated_at:
  content: '2026-12-29T19:07:43.234Z'
labels:
  - next
  - discovery
  - measurement
dependencies:
  - STR-20
references:
  - tests/Strata.Core.Tests/DiscoveryComparisonTests.cs
  - tests/Strata.Core.Tests/DiscoveryTests.cs
priority: high
ordinal: 21000
workflow_history:
  - at: '2026-12-29T19:02:02Z'
    status: To Do
---

## Description

<!-- SECTION:DESCRIPTION:BEGIN -->
The original comparison covers only flat collections. Define the expected product paths before measuring. Distinguish the product directory from a bin directory that holds its executable.
<!-- SECTION:DESCRIPTION:END -->

## Acceptance Criteria
<!-- AC:BEGIN -->
- [ ] #1 Cover nested bin directories, multiple products from one publisher and prefixed maintenance executables.
- [ ] #2 Cover renames and moves between collection roots.
- [ ] #3 Group extra legacy detections by fixture type and explain their causes.
<!-- AC:END -->
