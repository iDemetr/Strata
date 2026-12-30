# Decisions

Read the entry for the constraint you are about to change.
The [product brief](../../docs/PROJECT.md) separates agreed scope from proposed features.

## D1 Share discovery between CLI and WinUI

A collection should yield the same products whichever client opens it.
Both clients call [ApplicationDiscovery](../../src/Strata.Core/Library/ApplicationDiscovery.cs)
in Strata.Core. The core namespace is `CORE` and only Desktop depends on WinUI.
A discovery change also affects the next snapshot. Verify both the API and the affected clients.

## D2 Keep observations, classification, ownership and actions separate

Two programs can share a name, a publisher or a data folder.
Start with offline C# heuristics that work without a catalog.
Keep roles, owner candidates and supporting evidence distinct.
An optional external hint must retain its source and any disagreement with observed facts.
This can leave ownership unresolved. Preserve equally good candidates and skip automatic binding.
[Ownership tests](../../tests/Strata.Core.Tests/OwnershipTests.cs) cover insertion order and similar names.

## D3 Compare successful snapshots of one root

Superseded by [D7](#d7-observe-selected-roots-and-preserve-identity-uncertainty).

A missing path alone cannot distinguish removal from a move or a failed read.
[CollectionHistory](../../src/Strata.Core/History/CollectionHistory.cs) stores full paths
and capture times in JSON and compares against the last successful scan, ignoring case.
This makes the prototype inspectable. Rewriting the file costs more as it grows,
and replacement at an unchanged path is invisible.
[History tests](../../tests/Strata.Core.Tests/HistoryTests.cs) cover lost access and invalid input.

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
Use GitHub Issues for assignments, dependencies and evidence.
This requires network access and appropriate GitHub permissions for updates.
A Git clone alone does not include subsequent issue history.

Historical IDs STR-01 through STR-24 map to issues #1 through #24.
Each imported issue links to its original record. GitHub dates reflect the import.

## D7 Observe selected roots and preserve identity uncertainty

[ApplicationDiscovery](../../src/Strata.Core/Library/ApplicationDiscovery.cs)
accepts explicitly selected collection roots. The single-root API remains available.
[CollectionFolderSource](../../src/Strata.Core/Library/CollectionFolderSource.cs)
limits traversal to supported collection and launch locations, skips directory redirects,
and records maintenance executables as components. Source and search implementations
are selected through [ModuleRegistry](../../src/Strata.Core/Modules/ModuleRegistry.cs).

Strict discovery rejects failed reads. Browse can return partial results with issues.
Entries retain evidence, status and ambiguity. Only supported products enter the library.
[CollectionHistory](../../src/Strata.Core/History/CollectionHistory.cs) compares
successful observations of a fixed root set. Multi-root updates require explicit opt-in.
Executable metadata can suggest a move or replacement, and junction aliases can refer
to one observed installation. Equal metadata cannot prove identity. Failed root reads
leave the previous snapshot intact. This costs a metadata read and additional JSON storage.

## D8 Keep recognition hypotheses separate from installation identity

A path can contain several products, components or releases. A matching filename,
uninstaller or directory layout supplies evidence, and can leave identity unresolved.
[ApplicationDiscovery](../../src/Strata.Core/Library/ApplicationDiscovery.cs)
retains executable hypotheses and competing roles. [CollectionHistory](../../src/Strata.Core/History/CollectionHistory.cs)
keeps present but unresolved paths separate from missing ones. Explicit
[CatalogStore](../../src/Strata.Core/Library/CatalogStore.cs) choices identify a
specific executable by path and hash. A replacement must not inherit those choices.

For #30, #31 and #32, check each issue's current scope and prerequisites before
implementation. Preserve evidence and uncertainty across boundaries. A graph is
required as a logical model by SEM-02 and [D12](#d12-interpret-storage-through-evidence-and-unknowns). The physical storage representation remains open. Verify
positive and near-miss cases in [DiscoveryHypothesisTests](../../tests/Strata.Core.Tests/DiscoveryHypothesisTests.cs)
[HistoryTests](../../tests/Strata.Core.Tests/HistoryTests.cs) and
[CatalogStoreTests](../../tests/Strata.Core.Tests/CatalogStoreTests.cs), including
a changed executable at the same path. A recognition hint must not authorize
launch or cleanup. This limits automatic matches and can require user review.

## D9 Retain passports without promoting tentative identity

[Installation history](../../docs/InstallationHistory.md) records successful
observations and keeps explicit catalog identities separate from metadata-based
continuity. [Passports](../../src/Strata.Core/History/InstallationPassports.cs)
are updated only from a new successful snapshot. Ambiguous noncatalog identities
are omitted, and only confirmed catalog copies accept user-supplied associations.
Missing paths remain unconfirmed until an operator records external evidence.

Deleting a passport leaves a suppression marker and does not change the catalog,
snapshots or files. This preserves independent histories and prevents replay from
recreating a deleted passport. Tentative continuity can change, so a later
observation may receive a new identity. The history file grows with observations
that change and must be kept private. These records never authorize actions.

## D10 Use SQLite for the shared path index

The operator selected SQLite for the [path index](../../docs/Search.md)
to support direct queries and transactional row changes. The
[store](../../src/Strata.Core/Indexing/SqliteIndex.cs) keeps one row per path
and checks a revision before committing changes. General search and status
can run without constructing the full collection. Substring matching still
scans rows and refresh still needs a complete snapshot in memory. The database
uses a Strata collation for Windows path comparisons and requires a SQLite runtime.

Import into a separate file preserves legacy JSON. Optional file evidence
requires explicit roots because version resources and shortcut paths disclose
more information than directory listings. See the [storage tests](../../tests/Strata.Core.Tests/SqliteIndexTests.cs)
and [evidence workflow](../../tests/Strata.Core.Tests/EnrichedIndexTests.cs).

## D11 Define coverage over the accessible disk namespace

The target index covers the accessible disk namespace across volumes. Priority roots
control discovery order and effort, and do not define the boundary of coverage.
[Coverage specification](../../docs/CoverageSpecification.md) owns the scope and
reporting contract. D7 describes the current selected-root discovery workflow.

Track physical enumeration, semantic classification, relationships and freshness
independently. A path can be enumerated while its purpose or owner remains unknown.
A roots-only index would be cheaper but could miss portable applications and data
outside conventional locations. Broad coverage costs more I/O and storage and must
expose inaccessible, excluded and unobserved areas. Verify with a fictional volume
containing an application and data outside priority roots, plus an inaccessible area.

## D12 Interpret storage through evidence and unknowns

[Storage semantics](../../docs/StorageSemantics.md) distinguishes observed storage,
purpose, application use and ownership. An application may use a shared location
without owning it. Start with unknowns and add supported hypotheses with their
sources and conflicts. A score measures rule evidence.

Treating every recognized name or use as ownership would simplify attribution but
could authorize unsafe actions on shared or personal data. Keeping uncertainty
requires review and can leave links unresolved. Verify a fictional shared folder
used by two applications and a similarly named unrelated folder. Neither may be
classified as solely owned from name or use alone.

## D13 Keep evidence collection and tracking selective

[D10](#d10-use-sqlite-for-the-shared-path-index) selects the index store. Directory
enumeration does not require optional file evidence or a detailed file journal.
Keep application and folder history by default. Detailed journaling is selective
and time-limited. Extended installer tracking requires consent for each launch and
attributes only actions of the installer and demonstrably related processes.

Collecting all metadata and continuously journaling every file would increase
storage, privacy exposure and tracking cost. Selectivity leaves gaps that must be
visible. These design choices do not authorize a live scan or tracking session.
Verify fictional observations with evidence disabled and enabled, journal expiry,
and unrelated processes excluded from installer attribution.
