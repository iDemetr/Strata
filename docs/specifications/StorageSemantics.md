---
name: storage-semantics
description: Storage roles and evidence requirements.
genre: reference
mode: DocumentMode
status: live
---

# Storage semantics specification

## Status

This document defines target semantics and acceptance criteria independently of
implementation progress. See [D12](../decisions/D12.md) for the decision and
[CoverageSpecification](CoverageSpecification.md) for physical coverage and
observation time. [RecognitionSpecification](RecognitionSpecification.md)
defines product and installation recognition.

## SEM-01 Separate role, ownership, use and origin

Every observed file or folder may have zero or more role hypotheses, including
an unknown role. Roles describe purpose, such as executable, settings, cache,
save or personal document. A folder may contain mixed roles. A role does not
identify an owner or establish value.

Ownership identifies the installation or other entity responsible for an item.
Usage identifies an entity that consumes or accesses it. Provenance describes
how or from where it originated. These relationships are independent. An
application can use a personal document without owning it. A download source
does not own the resulting independent copy. Unknown ownership means no
supported owner is established. It does not mean unused, orphaned or safe to
remove.

## SEM-02 Represent relationships with evidence

Represent files, folders, products, installations and other relevant entities
as nodes with typed edges for containment, ownership, usage and provenance.
Containment describes observed location only. Retain multiple candidates,
contradictions and unresolved relationships. Each edge must carry its source,
observation time, scope and confirmation status. Explicit user assertions
must retain their scope and provenance. Changes must not silently transfer
relationships to a replacement installation at the same path.

Evidence may include observed structure and metadata, application manifests,
registry records, documented rules, installation observations or explicit user
input. Record the particular source and its limits. A manifest or registry
record may describe intent or a stale installation. Names, proximity, scores
and rule matches are hints. No single hint establishes exclusive ownership.
Observed use alone does not establish ownership. An explicit assertion is
reviewable and does not authorize an action by itself.

## SEM-03 Preserve independent copies and uncertainty

Distinct copies remain distinct objects even when names, content or hashes
match. A shared product identity does not collapse installation identities or
their data. Link copies only with evidence of a particular relationship.
Deduplication and physical storage identity are separate questions.

Personal and private content remains protected even when an application uses
it. Mixed folders inherit no blanket ownership from their location. Shared,
conflicting, unknown or ambiguous content remains protected from cleanup.
A label, score or absence of known owners never authorizes deletion, movement
or cleanup. Action authorization requires a separate explicit workflow.

## SEM-04 Measure coverage alongside conclusions

Report the requested scope, observed scope, freshness and incomplete regions.
Keep inaccessible, unobserved, stale and successfully observed regions
distinguishable. A missing observation cannot prove deletion or uninstall.
Retain the last successful observation when access fails. Report logical
bytes separately from any supported physical measurements. Do not infer
physical allocation from logical size. Coverage and time rules belong to
[CoverageSpecification](CoverageSpecification.md).

## SEM-05 Unknown role storage summary

The first implementation shall query the saved snapshot for a requested absolute
directory. Access to the index database is allowed. The query shall perform no
I/O on indexed objects. Include files for which `StorageRoles.Classify` returns
`Unknown`. Ownership and usage are independent of this filter. A known owner
does not exclude a file with unknown role. An unknown owner does not include a
file with a known role. Preserve ambiguity in ownership and usage separately.

Group unknown files by the immediate child directory of the requested root.
Include a separate bucket for files directly in the root. Each file contributes
once. Directory entries do not add their own logical size to descendant totals.
Use path boundaries and Windows path comparison consistently. Exclude paths
outside the root and do not follow redirects to expand the scope.

For each bucket report disjoint fresh and stale file counts, known logical
bytes and unknown-size counts. A known zero contributes zero bytes and is not
an unknown size. A stale record remains stale even if its path still appears
in the index. Preserve coverage gaps and unavailable regions separately, with
no invented file counts or sizes for unobserved content. Physical sizes remain
unavailable unless supported by evidence under the coverage specification.

Rank buckets by descending fresh known logical bytes, then by deterministic
path order. Use the requested scope path as the direct-file bucket's sort key.
The direct-file bucket counts toward the limit. Return
the requested top limit and totals for omitted buckets, including the same
fresh and stale counters. Report the scope totals so returned and omitted
counters reconcile. Labels describe observations and never recommend cleanup.

## SEM-06 Falsifiable examples

All names and measurements below are fictional.

| Case | Expected result |
| --- | --- |
| Root contains a fresh unknown file of 4 bytes and child A contains one of 9 bytes | Two buckets, A first and the direct-file bucket second. |
| A has fresh sizes 9 and unknown, and a stale size 7 | Fresh count 2, fresh known bytes 9, fresh unknown-size count 1, stale count 1, stale known bytes 7. |
| A and B each have 9 fresh known bytes, limit 1 | Stable path order selects A. B contributes to omitted totals. |
| A has unknown role and a known owner, B has a known role and unknown owner | Only A enters the summary. |
| A has unknown role and conflicting owner candidates | A enters the summary. Its candidates remain distinct from usage evidence. |
| An inaccessible child has no observations | Report the gap without asserting zero actual bytes or deletion. |
| An application opens a personal document | Record usage if supported. Preserve personal protection and unresolved ownership. |
| Two installations contain equal file hashes | Keep distinct copies. Equal hashes establish neither common ownership nor cleanup permission. |
| A directory has a redirect outside the root | Do not traverse or count its target as part of this query. |

## SEM-07 Discover data across a saved index

Offer candidate resources across the observed index without requiring a product catalog
or a detailed file journal. Correlate application-data locations with executable metadata
or installation layout and preserve the source and uncertainty of each association.
Names outside that context do not establish use. Preserve separate copies and shared
or conflicting associations, including a repository used by multiple applications.
Explicit user choices remain independent of inferred links and survive missing applications.

Expose paths, overlapping role hypotheses, known bytes, unknown sizes, observation state,
evidence and review recommendations. A save under a cache remains a save candidate.
Assess value and reproducibility separately from association and protection. Stale or
unavailable observations remain incomplete, and missing observations do not prove deletion.
Provide an independently disableable value assessor. Disabling it must preserve
resource discovery and association evidence.
Use neighboring indexed files to qualify fixture, bundled resource and modification
hypotheses. Preserve role hints when context suggests a different value. Report
the supporting structure and its limits. Group context does not establish purpose,
ownership or permission to act. A modification package must not confer its
context on unrelated sibling packages.
Verify the fictional game, application profile, shared repository and unrelated lookalike
with the journal disabled. Pass only explicitly chosen resources to the shared selection
contract. Discovery and value assessments grant no action authorization.

## SEM-08 Distinguish progress from other data

Evaluate save candidates using evidence of game progress separately from user-created
content, settings, service markers and test fixtures. Preserve competing roles and
their sources when evidence is inconclusive. A save under a cache remains a candidate,
while a fixture with a save-like name alone must not establish progress.
Report uncertainty and leave selection to the user. Assess value independently of
association and protection, including when observations are stale or unavailable.
See [COV-7](CoverageSpecification.md#cov-7-compare-data-recognition-against-an-external-reference)
for independent comparison and [#66](https://github.com/iDemetr/Strata/issues/66) for implementation.

## SEM-09 Present detected add-ons for review

Expose detected mods, plugins and extensions in the associated game or application
passport with evidence and uncertainty. Let users choose whether to retain a list of
names or select files. Do not select add-on files by default or assume they can be
downloaded again. Accompanying instructions alone do not establish independent user
value. Protect private or modified data and preserve unresolved associations.
Detection grants no permission to copy or remove files.
See [#67](https://github.com/iDemetr/Strata/issues/67) for detectors and
[#68](https://github.com/iDemetr/Strata/issues/68) for passport selection of names or files.

See [D17](../decisions/D17.md) for the detector boundaries.

## Evidence

[GlobalDataTests](../../tests/Strata.Core.Tests/GlobalDataTests.cs),
[GroupContextTests](../../tests/Strata.Core.Tests/GroupContextTests.cs),
[DataAssociationTests](../../tests/Strata.Core.Tests/DataAssociationTests.cs) and
[GlobalDetectorTests](../../tests/Strata.Core.Tests/GlobalDetectorTests.cs) target
cross-index discovery, associations and detector contributions for SEM-07.

[UnknownStorageTests](../../tests/Strata.Core.Tests/UnknownStorageTests.cs) targets
SEM-05 and the bucket, size, scope and ordering examples in SEM-06.
[InstallationRelationshipTests](../../tests/Strata.Core.Tests/InstallationRelationshipTests.cs)
targets distinct copies, conflicting evidence and replacement boundaries in SEM-02 and SEM-03.
These sources identify checks, and do not establish a passing run.
