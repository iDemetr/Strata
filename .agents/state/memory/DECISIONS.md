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

Superseded by [D7](#d7-observe-selected-roots-and-preserve-identity-uncertainty).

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

## D7 Observe selected roots and preserve identity uncertainty

[ApplicationDiscovery](../../../src/Strata.Core/Library/ApplicationDiscovery.cs)
accepts explicitly selected collection roots. The single-root API remains available.
[CollectionFolderSource](../../../src/Strata.Core/Library/CollectionFolderSource.cs)
limits traversal to supported collection and launch locations, skips directory redirects,
and records maintenance executables as components. Source and search implementations
are selected through [ModuleRegistry](../../../src/Strata.Core/Modules/ModuleRegistry.cs).

Strict discovery rejects failed reads. Browse can return partial results with issues.
Entries retain evidence, status and ambiguity. Only supported products enter the library.
[CollectionHistory](../../../src/Strata.Core/History/CollectionHistory.cs) compares
successful observations of a fixed root set. Multi-root updates require explicit opt-in.
Executable metadata can suggest a move or replacement, and junction aliases can refer
to one observed installation. Equal metadata cannot prove identity. Failed root reads
leave the previous snapshot intact. This costs a metadata read and additional JSON storage.

## D8 Keep recognition hypotheses separate from installation identity

A path can contain several products, components or releases. A matching filename,
uninstaller or directory layout supplies evidence, and can leave identity unresolved.
[ApplicationDiscovery](../../../src/Strata.Core/Library/ApplicationDiscovery.cs)
retains executable hypotheses and competing roles. [CollectionHistory](../../../src/Strata.Core/History/CollectionHistory.cs)
keeps present but unresolved paths separate from missing ones. Explicit
[CatalogStore](../../../src/Strata.Core/Library/CatalogStore.cs) choices identify a
specific executable by path and hash. A replacement must not inherit those choices.

For #30, #31 and #32, check each issue's current scope and prerequisites before
implementation. Preserve evidence and uncertainty across boundaries. A graph is
one possible representation of relationships, subject to evaluation. Verify
positive and near-miss cases in [DiscoveryHypothesisTests](../../../tests/Strata.Core.Tests/DiscoveryHypothesisTests.cs)
[HistoryTests](../../../tests/Strata.Core.Tests/HistoryTests.cs) and
[CatalogStoreTests](../../../tests/Strata.Core.Tests/CatalogStoreTests.cs), including
a changed executable at the same path. A recognition hint must not authorize
launch or cleanup. This limits automatic matches and can require user review.

## D9 Retain passports without promoting tentative identity

[Installation history](../../../docs/InstallationHistory.md) records successful
observations and keeps explicit catalog identities separate from metadata-based
continuity. [Passports](../../../src/Strata.Core/History/InstallationPassports.cs)
are updated only from a new successful snapshot. Ambiguous noncatalog identities
are omitted, and only confirmed catalog copies accept user-supplied associations.
Missing paths remain unconfirmed until an operator records external evidence.

Deleting a passport leaves a suppression marker and does not change the catalog,
snapshots or files. This preserves independent histories and prevents replay from
recreating a deleted passport. Tentative continuity can change, so a later
observation may receive a new identity. The history file grows with observations
that change and must be kept private. These records never authorize actions.

## D10 Use SQLite for the shared path index

The operator selected SQLite for the [path index](../../../docs/Search.md)
to support direct queries and transactional row changes. The
[store](../../../src/Strata.Core/Indexing/SqliteIndex.cs) keeps one row per path
and checks a revision before committing changes. General search and status
can run without constructing the full collection. Substring matching still
scans rows and refresh still needs a complete snapshot in memory. The database
uses a Strata collation for Windows path comparisons and requires a SQLite runtime.

Import into a separate file preserves legacy JSON. Optional file evidence
requires explicit roots because version resources and shortcut paths disclose
more information than directory listings. See the [storage tests](../../../tests/Strata.Core.Tests/SqliteIndexTests.cs)
and [evidence workflow](../../../tests/Strata.Core.Tests/EnrichedIndexTests.cs).
