---
name: recognition-architecture
description: Current recognition hypotheses and maintenance classification.
genre: reference
mode: DocumentMode
status: live
---

# Recognition in CORE

See the [contract](../specifications/RecognitionSpecification.md) and the
[topology study](../research/RecognitionTopology.md).

## Structural hypotheses in CORE

This page describes the implementation separately from the topology study.
Its hypotheses are not independent labels for the study.

[CollectionFolderSource](../../src/Strata.Core/Plugins/Sources/CollectionFolderSource.cs) examines a bounded number of levels and conventional
launch locations. It probes immediate children of an anchored top-level
folder because a suite can contain independent products. It does not recursively
promote arbitrary descendants of an anchored product. Known collection containers
may extend the bounded traversal. Reparse points and personal or maintenance
subtrees are excluded. Strict discovery still fails on unreadable locations,
while browsing records access issues.

An executable name matching its folder is one signal. It cannot distinguish an
independent application from a component by itself. A nested candidate without
independent game, uninstaller or managed sidecar evidence remains unresolved.
An executable-bearing ancestor adds a competing component hypothesis. A matching
nested executable with independent evidence can be a product candidate. These are inferences,
and an uninstaller does not prove installation.

Each executable retains a path, a proposed role, a stem-based group and reasons.
A matching stem does not suppress other possible launch targets. Multiple
targets leave the main executable unselected. Discovery distinguishes
insufficient evidence, competing roles and multiple launch targets.
For nested directories with distinct executable stems, a possible collection
retains the individual hypotheses without becoming one product. The group is
a hint, not a persistent identity or permission to launch. Version-shaped directories are
associated as possible releases of their parent and their targets remain
separate. Package manifests identify a package candidate without establishing
its contained product or module identities. Filename and directory evidence
cannot establish ownership. The bounded collection detector uses structural
signals. The separate [indexed card view](../../src/Strata.Core/Plugins/Library/IndexedCards.cs)
can incorporate saved PE and shortcut metadata, manifest observations and
explicitly requested registry or package evidence. These sources remain
attributed and cannot establish ownership.

The [plugin settings](../../src/Strata.Core/Plugins/Configuration/PluginSettings.cs)
load validated declarative rules and scan limits at startup. The
[module registry](../../src/Strata.Core/Plugins/Contracts/ModuleRegistry.cs)
selects compiled capabilities. External rule packs add hypotheses and conflicts
without changing the bundled detector outcome.

[ApplicationDiscovery](../../src/Strata.Core/Library/ApplicationDiscovery.cs) keeps directory keys for compatibility. Product
hypotheses retain distinct executable entry points within that directory.
Matching managed sidecar filenames can corroborate an entry point, while
maintenance and support names remain separate hypotheses. Sidecars do not
establish product ownership or prove that two entry points belong together.

Catalog IDs can represent separate copies in the same folder when their
registered executable targets differ. An explicitly added alternate stays
with its selected ID. History records the selected target for each confirmed
catalog copy. A replacement at the same path does not inherit the previous
copy's settings. Ambiguous discovery alone does not establish an installation
signature or authorize actions.

## Contextual maintenance recognition

Recognition compares executable names with nearby candidates in the same folder.
Bare uninstall spellings remain maintenance. A named uninstall entry requires
a matching peer to be classified as maintenance. A product whose own name
contains the word is retained as a candidate. An unmatched named uninstall
entry remains uncertain.

Portable folder suffixes and version segments can support a root stem match.
An architecture copy with the same executable name is retained as a component
hypothesis when the root copy is present. Neither the name nor the pair
establishes ownership. Explicit catalog choices remain separate.
