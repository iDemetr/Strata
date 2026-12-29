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

A single task list forces every reader to load old work and every writer to edit the same file.
Use [Backlog.md](https://github.com/MrLesk/Backlog.md) with one file per task and the original STR IDs.
The [configuration](../../../backlog/config.yml) limits reads and writes to this checkout.
Git carries the records. The tracker performs no commits or remote operations.
The trade-off is a local Node.js tool install and coordination across separate worktrees.
Revision checks cover the copy being edited. They cannot reserve work in another clone.

## D5 Use English for durable project knowledge

The operator chose a single working language to reduce the context spent on instructions.
Write agent guidance, memory, issues, evidence and new documentation in English.
Speak Russian with the operator. Preserve exact UI strings, test literals and direct quotes.
Keep historical source material in its original language until there is a reason to revise it.
