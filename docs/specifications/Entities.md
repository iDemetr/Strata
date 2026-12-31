---
name: entity-model
description: Shared entity model and acceptance criteria for M4.0.
genre: reference
mode: DocumentMode
status: live
---

# Shared entities

These are agreed M4.0 targets ahead of M4–M6.
See [D15](../decisions/D15.md) for the binding choice and its cost.
[Storage semantics](StorageSemantics.md) and [recognition](RecognitionSpecification.md)
continue to govern evidence and identity.

## ENT-01 Extend types without changing consumers

Indexed observations, plugin detectors and declarative rules produce facts about shared entities.
A type has an extensible identifier, independent of its display label.
Consumers use shared capabilities and relationships within supported resources.
Adding a type within those capabilities MUST require no changes to archive, analysis or
maintenance consumers.

Add a fictional unknown detector last to a contract fixture.
Verify its facts are available to all three consumers with zero consumer changes.
A new branch for the fictional type in any consumer fails this criterion.
Real archive integration remains M4 work under [#12](https://github.com/iDemetr/Strata/issues/12).

## ENT-02 Preserve identity and evidence

An entity's identity MUST remain independent of its label and path.
Preserve properties, roles, evidence and its provenance, state, freshness, gaps and protection.
Multiple contributors may supply conflicting facts without silently replacing one another.
Verify that renaming a label preserves identity and that a replacement at the same path
does not inherit the previous installation's choices.
A matching name or hash alone must not merge independent copies.
See [D8](../decisions/D8.md) and [SEM-02](StorageSemantics.md#sem-02-represent-relationships-with-evidence).

## ENT-03 Compose relationships

Relationships MUST support multiple entities on either side and preserve their evidence.
Keep containment, ownership, usage and provenance distinct.
A shared resource appears once while retaining links to each contributing application.
Verify that one application can use several resources and one resource can serve several
applications without implying exclusive ownership.
Two independent copies remain separate even when their contents match.

## ENT-04 Support user-selected data

DataSet is one entity kind.
Users can select arbitrary files and directories from multiple roots without recognition
or an associated application.
Selections and explicit user-set links persist after uninstall and remain attributable to the user.
DataSets can compose selections from several roots without duplicating a shared resource.
Verify a manual DataSet remains available after its associated application disappears.
A failed scan must not be interpreted as uninstall.
Preserve user choices across rescans without transferring them to a replacement installation.

## ENT-05 Preserve conflicts and action boundaries

Core owns I/O and action authorization.
A detector contributes evidence and cannot authorize an action.
Preserve protection for shared, uncertain and personal data under
[SEM-03](StorageSemantics.md#sem-03-preserve-independent-copies-and-uncertainty).
A VS Code settings selection can relate to the application while retaining user selection.
A save identified inside a cache must retain both role hypotheses and their sources.
A cache label alone cannot authorize removal of the save.

## ENT-06 Match capabilities to supported resources

Consumers MUST match the capabilities they need against shared resource descriptions.
For files and directories, descriptions expose physical locations and membership.
Supported resource kinds and unknown optional properties must be distinguishable.
An unsupported resource must be reported as unsupported, never as successfully handled.

Reapply new rules to a fresh index and expose the resulting facts through the same
capabilities, without type-specific consumer changes.
For the fictional detector in ENT-01, verify that archive, analysis and maintenance
each obtain the selected resource list, its known byte count and protection state.
Unknown sizes remain unknown and protected resources remain protected.
A type label alone or a successful empty result for an unsupported resource fails this check.

## Evidence and scope

These criteria are accepted targets.
Contract fixtures can verify the shared boundary before real archive integration.
M4–M6 workflows require their own implementation and verification.
Registry resources remain later work.
No Ludusavi dependency is required by this contract.
No implementation or passing test is established by this specification.
