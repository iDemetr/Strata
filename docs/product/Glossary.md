---
name: strata-glossary
description: Define terms used for Strata recognition, identity and storage.
genre: reference
mode: DocumentMode
status: live
---

# Strata glossary

These terms distinguish observations, identities and permissions.
See the [recognition specification](../specifications/RecognitionSpecification.md) and
[storage semantics](../specifications/StorageSemantics.md) for acceptance rules.

| Term | Meaning |
| --- | --- |
| Product | An application or game identity that can have multiple installations or versions. |
| Installation | A particular copy of a product with its own identity and history. The same path can later hold a replacement. |
| Recognition hypothesis | A possible interpretation of observed executables or roles, with evidence and alternatives. It does not confirm identity. |
| Catalog identity | An explicitly recorded identity for a selected copy. Choices must not transfer to a replacement at the same path. |
| Score | A measure of rule evidence. It does not establish ownership probability or data value. |
| Passport | A retained record of installation observations and explicitly linked data. See [installation history](../guides/InstallationHistory.md). |
| IsGhost | An entity the detector has not confirmed. Missing paths, offline drives and failed scans do not prove uninstall. |
| Role | The apparent purpose of a file or folder, such as cache, settings or personal document. Roles do not establish ownership. |
| Ownership | A supported relationship identifying the entity responsible for an item. Use and provenance are separate relationships. |
| Usage | Evidence that an entity accesses or consumes an item. An application can use a personal document without owning it. |
| Provenance | Evidence of how or where an item originated. A download source does not own the resulting independent copy. |
| Coverage | The observed scope and its gaps, freshness and available evidence. See [coverage](../specifications/CoverageSpecification.md). |
| Logical size | The reported length of file content. It does not measure physical disk allocation. |
