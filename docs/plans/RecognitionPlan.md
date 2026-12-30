---
name: recognition-plan
description: Recognition work dependencies and issue links.
genre: reference
mode: DocumentMode
status: live
---

# Recognition engineering plan

This plan records the work breakdown and dependencies for CORE and the CLI.
The [specification](../specifications/RecognitionSpecification.md) owns the
acceptance contract. Check each linked issue for current progress and the
specification's evidence sources for test coverage. Platform plugins for .NET,
Qt and Electron remain deferred in this plan. No recognition result authorizes an action.

## [A · Contextual maintenance and portable roots](https://github.com/iDemetr/Strata/issues/47)

Cover G1-03 through G1-08 and G8-01. Extend DiscoverySignals and
ApplicationDiscovery with contextual maintenance evidence. Compare complete
normalized names and recognized maintenance prefixes and suffixes against
neighboring candidates. Preserve a matching product whose name contains
uninstaller terminology. Keep architecture subdirectories as alternatives
when the portable root has independent support.

The discovery layer owns classification evidence and rejection reasons.
Expose role, evidence and path for every executable. Check spaced names,
short uninstall spellings, a product named Uninstaller and a peer's actual
uninstaller. Include a root and architecture pair with equal evidence.

## [B · Explainable ranking](https://github.com/iDemetr/Strata/issues/48)

Depends on A. Cover G1, G2, G3, G5, G6 and G7. CORE ranks candidates using
context, exact normalized stem, recognized launcher or architecture variants,
and root versus nested location. Preserve conflicting roles and stable display
ordering. Return a recommendation separately from the principal process and
the explicitly selected user target. A service-only product has no user target.
The CLI displays reasons, alternatives and ties without making a selection.

Exercise root versus nested UI, broker and tray alone, shell versus archive,
game versus bootstrapper, and service-only cases. Check equal scores, missing
markers and misleading helper bundles. Removing evidence must not silently
select a target or merge identities.

## [C · Product cards and copy views](https://github.com/iDemetr/Strata/issues/49)

Cover G4-03, G5 and G7. The library owns explicit product grouping and
per-installation versions, IDs and selections. Keep catalog copy IDs and
settings independent. Group only confirmed product associations. Expose a
reversible system-component and runtime filter in CORE and CLI browse.
Filtering preserves observations and never hides ordinary products merely
because they contain modules.

Check two confirmed versions on one card, equal names with unconfirmed
identity, standalone system components and a normal application with services.
Changing one copy's target or settings must leave its sibling unchanged.

## [D · Typed relationships and passports](https://github.com/iDemetr/Strata/issues/50)

Depends on C. Cover G2 through G5. History and the library retain typed
Contains, Uses and possible-duplicate relationships with source, evidence,
uncertainty and copy IDs. Distinguish embedded tools from independent products.
Represent a confirmed server with its own passport and an evidenced child
relationship. Distribution and dependencies have distinct meanings.

Expose relationships in CORE and CLI inspection and history. Validate references
and preserve older observations without inventing relationships. Test nested
engines, shared utilities, contradictory evidence, unavailable copies and
replacement at the same path. Never transfer choices by name or location.

## [E · Sourced aliases and folder hints](https://github.com/iDemetr/Strata/issues/51)

Depends on C. Cover G6. The library stores alias text, source and associated
identity where explicitly established. Search includes sourced aliases.
Folder-derived aliases remain tentative hints. CLI search and inspection show
the source and competing matches. Test explicit versus inferred aliases,
same-name products and platform API markers without game identity.

## Integration and compatibility

Integrate A before B and C before D and E. CORE owns decisions and structured
evidence. CLI renders those results and accepts explicit selections. Extend
serialized records with optional fields and defaults for older catalogs and
history. Reject invalid references and preserve existing IDs, exclusions,
links and passports. Do not reinterpret old tentative records as confirmed.
Keep existing single-copy commands usable and add explicit ID selection for
card-level operations.

Use reviewed in-memory fixtures or confined fictional fixtures with verified
boundaries. Check round trips, old formats, offline roots, changed hashes,
duplicate names, conflicting targets and failed scans. No full host suite,
target execution or live system probes are part of this plan.

## Acceptance comparison

Use one private offline sample of saved observations for baseline and proposed
results. Record the input fingerprint and implementation versions. Compare
recommendations, unresolved ties, roles, card counts, per-ID choices and
relationship evidence. Review every changed recommendation against the
specification and retain false positives and regressions as fictional fixtures.
Report only anonymized evidence and limitations in GitHub Issues. Keep
machine-specific counts, raw paths and reports private. No saved path is opened
during comparison.
