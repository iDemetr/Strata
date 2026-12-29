# Decisions

Read the entry for the constraint you are about to change.
The [product brief](../../../docs/PROJECT.md) separates agreed scope from proposed features.

## D1 Share discovery between CLI and WinUI

A collection should yield the same products whichever client opens it.
Both clients call [ApplicationDiscovery](../../../src/Strata.Core/Library/ApplicationDiscovery.cs)
in Strata.Core. The core namespace is `CORE` and only Desktop depends on WinUI.
A discovery change also affects the next snapshot. Verify both the API and the affected clients.

## D2 Keep observations, classification, ownership and actions separate

Two programs can share a name, a publisher or a data folder.
Start with offline C# heuristics that work without a catalog.
Keep roles, owner candidates and supporting evidence distinct.
An optional external hint must retain its source and any disagreement with observed facts.
This can leave ownership unresolved. Preserve equally good candidates and skip automatic binding.
[Ownership tests](../../../tests/Strata.Core.Tests/OwnershipTests.cs) cover insertion order and similar names.

## D3 Compare successful snapshots of one root

A missing path alone cannot distinguish removal from a move or a failed read.
[CollectionHistory](../../../src/Strata.Core/History/CollectionHistory.cs) stores full paths
and capture times in JSON and compares against the last successful scan, ignoring case.
This makes the prototype inspectable. Rewriting the file costs more as it grows,
and replacement at an unchanged path is invisible.
[History tests](../../../tests/Strata.Core.Tests/HistoryTests.cs) cover lost access and invalid input.

## D4 Keep work items queryable and reviewable in Git

Superseded by [D6](#d6-coordinate-work-in-github-issues). Separate task files
kept reviews small, but independent clones could claim the same work.
See the [original records](https://github.com/iDemetr/Strata/tree/16cf23d1bd4dd2db1f9788bfe3d12760457893a9/backlog).

## D5 Use English for durable project knowledge

The operator chose a single working language to reduce the context spent on instructions.
Write agent guidance, memory, issues, evidence and new documentation in English.
Speak Russian with the operator. Preserve exact UI strings, test literals and direct quotes.
Keep historical source material in its original language until there is a reason to revise it.

## D6 Coordinate work in GitHub Issues

Contributors and agents need a single visible queue across machines.
Use [GitHub Issues](../../../TASKS.md) for assignments, dependencies and evidence.
This requires network access and appropriate GitHub permissions for updates.
A Git clone alone does not include subsequent issue history.
