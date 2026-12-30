# GLOBAL RULES

## Repo Map

Read the [safety invariant](#mandatory-safety-invariant) before work.

- `.agents/` holds procedures in `skills/` and durable knowledge in `memory/`.
- `docs/` explains the product. The [code map](docs/CodeMap.md) leads into `src/` and `tests/`.

## Talking to this operator

- Answer first, in Russian. Use plain words and explain unfamiliar terms.
- Write durable material in English, including issues. Preserve quotes, identifiers and UI literals.
- Challenge assumptions with a code location or a reproduction. Own mistakes promptly.
- Separate observations from inferences. A failed search alone cannot prove absence.
- Plan implementation and checks independently. Explain any change of course.
  Discuss changes to product scope or user data before acting.

## Your knowledge base

Load one relevant procedure or record and follow its links as needed.
Use only skills installed in this project or the active harness.
If one is missing, report the gap. Never load a skill from a development checkout.

| When it changes | What to keep | Where |
| --- | --- | --- |
| When a choice becomes binding | Constraint, decision and cost | [Decisions](.agents/memory/DECISIONS.md) |
| When a failure can recur | Symptom, mechanism, fix and source | [Pitfalls](.agents/memory/PITFALLS.md) |
| When a procedure changes | Repeatable steps and checks | [Project skills](.agents/skills/) |

Keep each fact in one place. Link to it from other layers.
Retire traps when their mechanism disappears. Verify archived claims against current code.

## Hard rules

1. An analysis request authorizes no edits.
   Before editing, run `git status --short` and preserve staged and unstaged work.
2. Apply the project's documentation rules first. Use `doc-gardener` when installed.
3. The operator authorizes delegation of independent work. Use `orchestrator` when installed.
   Include the [safety invariant](#mandatory-safety-invariant) in every assignment.
4. The coordinator checks the integrated result against the user scenario.
   For instruction changes, give a fresh reader a concrete task without the expected answer.
5. Run `git diff --check` and inspect new files separately.
   Use patch-hygiene before commits if installed.
   Report exactly what ran, what failed and what was skipped. Label partial runs explicitly.

# PROJECT RULES

## Mandatory safety invariant

This applies to every agent before any verification, including after compaction,
restart or handoff. Reread this file and pass this rule to every subagent, requiring
them to reread it before work.

- On the owner's real Windows PC, allow only necessary read-only discovery, scanning
  and analysis of authorized program roots and metadata. Never launch discovered
  software or installers, write to real targets or profiles, change permissions,
  OS configuration, services or registry, delete or move user data, start active
  watchers, install, uninstall or restore software.
- Other tests require disposable isolation with fictional data. Pure file fixtures
  may use a temporary sandbox only when real path boundaries are checked before
  and after resolving links. Tests that can affect processes, programs, the OS
  or registry require an isolated VM or equivalent environment without host data,
  or mocks. Real uninstall, restore and system actions require that isolation.
- Repository source edits, builds, documentation and private local reports under
  `docs/reports` are permitted workspace outputs. Starting a repository build or
  test runner does not authorize launching target programs. If isolation or path
  boundaries cannot be established, fail closed, continue safe work and report
  skipped checks accurately.

## Rules

Start with the [product brief](docs/PROJECT.md).
Strata helps Windows users identify applications, understand their data and trace changes.
CLI and WinUI call Strata.Core directly.

[GitHub Issues](https://github.com/iDemetr/Strata/issues) tracks work. Prefer assigned work, then unblocked `next`, then `priority: high`.
On authorized claims, assign `@me` and add `in progress`. Remove `in progress` and `next` on closure.
Record evidence or blockers without private data. Close only verified work.
For recognition or identity changes, read [D8](.agents/memory/DECISIONS.md#d8-keep-recognition-hypotheses-separate-from-installation-identity).
Use [README](README.md) for CLI and WinUI behavior and [tests/README.md](tests/README.md) for checks.
Full tests and UI exercises require an isolated VM.

For documentation changes use [doc-gardener-tool](.agents/skills/doc-gardener-tool/SKILL.md).

## Entities and terms

- **Score** measures rule evidence. It cannot establish ownership probability or data value.
- **IsGhost** means the detector has not confirmed the entity.
  Missing paths, offline drives and failed scans cannot establish uninstallation.
  Preserve the last successful snapshot.
- **Cleanup** must never be authorized by a name, dictionary entry or lack of a known owner.
- **Private evidence** includes machine paths, inventories and new scan reports. Keep it out of Git.
