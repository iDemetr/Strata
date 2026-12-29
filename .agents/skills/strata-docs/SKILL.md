---
name: strata-docs
description: Maintain Strata documentation when behavior, goals, decisions, or workflows change. Use for documentation audits, moving or pruning entries, and checking local links and skill metadata.
---

# Maintain Strata documentation

Start with a question from a new reader. For example, “If a program disappears
from a scan, can I safely delete its data?” Follow the links from the entry
point that reader would use. Write down what is missing, stale or contradictory.

## Give each fact one home

| Reader's question | Where the answer belongs |
| --- | --- |
| Where do I start working in this repository? | [AGENTS.md](../../../AGENTS.md) gives directions, shared constraints and links to workflows. |
| How do I run Strata and what does it read or write? | [README.md](../../../README.md) describes available behavior, examples and limitations. |
| What should Strata eventually do? | [PROJECT.md](../../../docs/PROJECT.md) separates agreed goals, open questions and proposals. |
| Why did we choose this approach? | [Decisions](../../state/memory/DECISIONS.md) record the constraint, choice and cost. |
| How can I resolve a recurring problem? | [Pitfalls](../../state/memory/PITFALLS.md) record the symptom, mechanism, fix and evidence. |
| What work is pending or verified? | Follow [strata-work](../strata-work/SKILL.md) for issue queries and updates. |
| How do I repeat this workflow? | Keep steps and checks in the relevant skill. |

Link to the owning entry from other pages. Keep task status, run logs and
one-off measurements out of permanent guidance. Treat archived notes as
historical context. Keep machine-specific paths and scan reports private.

## Edit one entry at a time

1. Find the existing answer and its incoming links. Verify behavior against
   the relevant code or a reproducible check. Verify intent against a recorded
   agreement. Leave uncertainty explicit when evidence is incomplete.
2. Revise the smallest entry that answers the question. Preserve unrelated
   edits and stable IDs. Give a new decision or pitfall the next unused number
   in its series and a searchable heading such as `## D1 Keep observations`
   or `## P1 Missing root`. Cite the test or command that proves a fix.
3. If a choice changes, link the old entry to its successor and explain why.
   When moving text, check the destination for lost qualifications, repair
   relative links in both directions, then remove the obsolete copy.
4. Read the result from the original entry point. Can a new reader answer
   the question without the conversation? Check old names and paths again.

## Verify the change

From the repository root with the .NET 10 SDK, run the [checker](scripts/CheckDocs.cs).

```powershell
dotnet run --file .agents/skills/strata-docs/scripts/CheckDocs.cs
git diff --check
```

The checker reads the three root guides and Markdown under `docs`, `.agents/state`
and `.agents/skills`, skipping the archive and reports. Keep `AGENTS.md` within
120 lines and each `SKILL.md` within 150. Use a lowercase hyphenated skill
directory and matching `name`, with a one-line `description` in front matter.
Review each `file:line` diagnostic, fix the source and rerun the checks.

Verify issue links and blockers with [strata-work](../strata-work/SKILL.md).
Manually check anchors, reference-style links and the meaning of moved text.
For changed instructions, try the affected steps using a temporary example
after checking the read and write locations. Report what you verified and
any remaining gaps.
