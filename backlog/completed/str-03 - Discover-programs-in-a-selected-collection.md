---
id: STR-03
title: Discover programs in a selected collection
status: Done
assignee: []
created_date: '2026-12-29T19:01:55Z'
labels:
  - discovery
dependencies:
  - STR-02
references:
  - src/Strata.Core/Library/ApplicationDiscovery.cs
ordinal: 3000
workflow_history:
  - at: '2026-12-29T19:01:55Z'
    status: Done
---

## Final Summary

<!-- SECTION:FINAL_SUMMARY:BEGIN -->
Added scan and scan --inspect for a temporary library. All 26 tests and the x64 build passed. On synthetic data the CLI found InkPad and Star Voyage, skipped the installer and associated Saves with the game.
<!-- SECTION:FINAL_SUMMARY:END -->
