---
name: recognition-specification
description: Recognition requirements and acceptance boundaries.
genre: reference
mode: DocumentMode
status: live
---

# Recognition decision specification

See [Storage semantics](StorageSemantics.md) for file and folder relationships,
ownership uncertainty and the unknown-storage summary contract.

## Status and boundaries

This specification records operator decisions for eight review groups. It defines
the acceptance contract independently of implementation progress. The anonymous
linked case identifiers are stable references for review and fictional fixtures.
See [D8](../decisions/D8.md) for the identity boundary and
[D12](../decisions/D12.md) for evidence and unknowns. The
[engineering plan](../plans/RecognitionPlan.md) links the work to its issues.

Keep observations, hypotheses, explicit catalog identity, ownership and action
authorization separate. A path, name, shared parent, sidecar or score cannot
confirm identity or ownership. Preserve competing interpretations and the reasons
for each. An operator may select a launch target explicitly. Recognition alone
must never launch a program, authorize cleanup or transfer settings to a
replacement. Record evidence and its source when presenting a relationship.

## Shared requirements

1. Retain the observed executable locations and distinguish direct, conventional
   nested and other locations. Record unavailable or incomplete coverage.
2. Keep launch candidates, helpers, services, maintenance, releases and unknowns
   distinct. Roles may remain unresolved. Never hide a plausible independent
   product merely because it is nested.
3. Rank recommendations deterministically using the linked group rules. Show the
   evidence and alternatives. A recommendation is optional and cannot execute.
4. Present one card per confirmed product. Retain each installation and version
   under that card with its own ID, passport and actions. Two embedded copies at
   different paths remain two instances. Preserve explicit choices per
   installation and per target. A replacement at
   the same location must not inherit them. A matching name is insufficient to
   merge installations or to confirm exclusive data ownership.
5. Test each case with fictional positive and counterexample fixtures. Verify
   exact candidates, roles, evidence, uncertainty and absence of automatic actions.
   Missing or contradictory evidence must retain an unresolved result.

## Relationships and state

The indexed card view must preserve separate installation instances and their
evidence. Conflicting manifest, registry, package or executable claims remain
visible. Reporting from saved evidence must not open indexed paths or authorize
actions. See [inventory and cards](../guides/IndexMonitoring.md).

The recognition model must expose a graph of typed relationships. Storage and
serialization are implementation choices. Every edge must retain its source,
observation date, evidence and confirmation status.

* `Contains` requires an observed canonical descendant within a verified scope.
  It describes location and cannot establish product ownership.
* `Uses` requires direct supporting evidence or an explicit relationship with
  a source reference. Proximity, matching names and a common distributor are
  insufficient. Keep the two instances of an embedded tool distinct.
* A possible duplicate remains a hypothesis. Confirmed product grouping changes
  presentation only. It never merges installation IDs, passports or actions.
* Alias records must retain their source. An alias can aid search and suggest
  folder hypotheses without proving identity. Never merge by alias alone.

When an installation is unavailable, preserve its last successful observation
and passport. An offline root, failed scan or missing executable cannot prove
uninstallation. A different executable at the same path is a possible
replacement and must not inherit the previous choices. A move requires current
verified catalog relinking to the existing ID. Preserve both locations and
dates. An unverified move remains unresolved.

The linked trees are fictional acceptance examples. Labels describe
expected roles and do not establish ownership. Paths are relative to an
invented collection.

## Case groups

- [Group 1 — Names, variants and maintenance · G1-01–G1-08](RecognitionCases.md#group-1-names-variants-and-maintenance)
- [Group 2 — Suites and multiple entry points · G2-01–G2-06](RecognitionCases.md#group-2-suites-and-multiple-entry-points)
- [Group 3 — Games and distribution platforms · G3-01–G3-04](RecognitionCases.md#group-3-games-and-distribution-platforms)
- [Group 4 — Nested engines and copies · G4-01–G4-03](RecognitionCases.md#group-4-nested-engines-and-copies)
- [Group 5 — System components and runtimes · G5-01–G5-02](RecognitionRoleCases.md#group-5-system-components-and-runtimes)
- [Group 6 — Aliases and game launchers · G6-01](RecognitionRoleCases.md#group-6-aliases-and-game-launchers)
- [Group 7 — Service and user entry points · G7-01](RecognitionRoleCases.md#group-7-service-and-user-entry-points)
- [Group 8 — Portable root and uninstall exception · G8-01](RecognitionRoleCases.md#group-8-portable-root-and-uninstall-exception)

## Acceptance evidence

For each linked case, compare a fictional positive fixture with the stated
counterexample. Assert the exact recommended target or unresolved outcome,
all retained alternatives, and the evidence and role for each. Check stable
ordering across equivalent observations, and confirm that changing or removing
evidence can lower confidence without silently merging identities. Verify that
no recognition result causes an action. Exercise explicit selection and
replacement separately from recognition. A passing fixture establishes the
specified behavior for that fixture only.

## Evidence sources

Existing test sources provide partial evidence for the contract.
They do not establish that every anonymous case has passed.

| Contract area | Test source and boundary |
| --- | --- |
| G1, G8 | [ContextualMaintenanceTests](../../tests/Strata.Core.Tests/ContextualMaintenanceTests.cs) and [LaunchRankingTests](../../tests/Strata.Core.Tests/LaunchRankingTests.cs) cover named maintenance, portable roots and architecture alternatives. |
| G2, G3, G4 | [SharedProductRecognitionTests](../../tests/Strata.Core.Tests/SharedProductRecognitionTests.cs) covers nested products, conflicting targets and distinct copies. |
| G5, G7 | [ProductCardTests](../../tests/Strata.Core.Tests/ProductCardTests.cs) covers reversible system filtering; [LaunchRankingTests](../../tests/Strata.Core.Tests/LaunchRankingTests.cs) covers service-only targets. |
| G6 | [CatalogAliasTests](../../tests/Strata.Core.Tests/CatalogAliasTests.cs) covers explicit aliases and older catalogs; [LaunchRankingTests](../../tests/Strata.Core.Tests/LaunchRankingTests.cs) covers platform markers. |
| Copy identity and relationships | [SharedProductCatalogTests](../../tests/Strata.Core.Tests/SharedProductCatalogTests.cs) and [InstallationRelationshipTests](../../tests/Strata.Core.Tests/InstallationRelationshipTests.cs) cover copy-specific choices and conflicting relationships. |
