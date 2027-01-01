---
name: knowledge-map
description: Find Strata specifications, current behavior, decisions and evidence by question.
genre: reference
mode: DocumentMode
status: live
---

# Strata knowledge map

Start with the [product brief](product/PROJECT.md) for scope and [README](../README.md)
for current CLI and WinUI behavior.
Read the [safety invariant](../AGENTS.md#mandatory-safety-invariant) before verification.

## Find the right record

| Question | Record |
| --- | --- |
| What does the product aim to do? | [Product brief](product/PROJECT.md) |
| What does a term mean? | [Glossary](product/Glossary.md) |
| What should Home show? | [Home dashboard](specifications/Dashboard.md), [D14](decisions/D14.md) |
| Where is the implementation? | [Code map](architecture/CodeMap.md) |
| Why was a choice made? | [Decision index](decisions/README.md), including [D8](decisions/D8.md) |
| How is recognition work planned? | [Recognition plan](plans/RecognitionPlan.md) |
| How is backup delivery planned? | [Backup plan](plans/BackupPlan.md), [first delivery](plans/BackupPlan.md#first-delivery) |
| What did the topology study establish? | [Recognition topology](research/RecognitionTopology.md) |
| What can recur? | [Pitfalls](../.agents/memory/PITFALLS.md), indexed by P-number |
| How do I perform a recurring procedure? | [Project skills](../.agents/skills/) |
| What was the old design? | [Historical archive](archive/) |

Specifications define agreed criteria. Guides and the code describe current behavior.
Plans organize work toward criteria and do not establish that checks passed.
Research records observations and limits. Decisions record accepted trade-offs.

## Trace agreed behavior

| Topic and criteria | Decisions | Implementation or test evidence |
| --- | --- | --- |
| [Coverage](specifications/CoverageSpecification.md) | [D7](decisions/D7.md), [D11](decisions/D11.md), [D13](decisions/D13.md) | [IndexCoverageTests](../tests/Strata.Core.Tests/IndexCoverageTests.cs) |
| [History, COV-6](specifications/CoverageSpecification.md#cov-6-history-and-reconciliation) | [D9](decisions/D9.md) | [EventContinuityTests](../tests/Strata.Core.Tests/EventContinuityTests.cs), [IsolatedHistoryTests](../tests/Strata.Core.Tests/IsolatedHistoryTests.cs) |
| [Storage semantics](specifications/StorageSemantics.md) | [D12](decisions/D12.md) | [OwnershipTests](../tests/Strata.Core.Tests/OwnershipTests.cs) |
| [Recognition](specifications/RecognitionSpecification.md) | [D8](decisions/D8.md) | [Recognition architecture](architecture/Recognition.md), [DiscoveryHypothesisTests](../tests/Strata.Core.Tests/DiscoveryHypothesisTests.cs) |
| [Lifecycle](specifications/Lifecycle.md) | [D13](decisions/D13.md) | Agreed targets; validate each LIFE criterion before marking it verified |
| [Entities](specifications/Entities.md) | [D15](decisions/D15.md) | M4.0 shared contract and [entity contract tests](../tests/Strata.Core.Tests/EntityContractTests.cs) |
| [Home](specifications/Dashboard.md) | [D14](decisions/D14.md) | Visual and interaction checks unverified |

## Use current behavior

| Task | Guide |
| --- | --- |
| Browse and launch library entries | [Library](guides/Library.md), [catalog examples](guides/CatalogExamples.md) |
| Search or inspect storage | [Search](guides/Search.md), [storage views](guides/StorageViews.md), [folder links](guides/FolderLinks.md) |
| Review evidence and uncertain directories | [Corroboration](guides/Corroboration.md), [directory review](guides/DirectoryReview.md) |
| Inspect history and offline evidence | [Installation history](guides/InstallationHistory.md), [offline reports](guides/OfflineReports.md) |
| Inspect changes and selective recording | [Index changes](guides/IndexChanges.md), [index journal](guides/IndexJournal.md), [inventory and monitoring](guides/IndexMonitoring.md) |
| Inspect recognition reports or extend behavior | [Recognition reports](guides/RecognitionReports.md), [plugins](guides/Plugins.md) |
| Review saves and add-ons or compare recognition | [Specialized recognition](guides/SpecializedRecognition.md), [save study](guides/SaveStudy.md) |

## Record discussion outcomes

For «Зафиксируй итоги обсуждения», use installed `requirements-management` when available.
Update the existing specification with a stable ID and observable criterion for agreed behavior.
Record binding choices with context and cost in the [decision index](decisions/README.md)'s records.
Leave unapproved options as proposals and recurring failures in [pitfalls](../.agents/memory/PITFALLS.md).
For unchanged outcomes, return the existing ID, location and status.
Link work and evidence by ID and report evidence gaps.

The [roadmap](https://github.com/iDemetr/Strata/issues/44) holds approved work.
The [proposals](https://github.com/iDemetr/Strata/issues/25) are optional and outside acceptance.
Use [GitHub Issues](https://github.com/iDemetr/Strata/issues) for ownership and progress.

## Verify a criterion

For [COV-6](specifications/CoverageSpecification.md#cov-6-history-and-reconciliation),
inspect [EventContinuityTests](../tests/Strata.Core.Tests/EventContinuityTests.cs) and
[IsolatedHistoryTests](../tests/Strata.Core.Tests/IsolatedHistoryTests.cs).
Follow [test selection](../tests/README.md) for isolation and the targeted command.
An attached test is not a recorded passing run.
