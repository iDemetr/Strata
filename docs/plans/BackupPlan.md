---
name: backup-plan
description: Plan portable file backup and restore for M4.
genre: reference
mode: DocumentMode
status: live
---

# M4 backup plan

Users select applications, datasets or paths, create a self-contained ZIP, verify it and restore
selected data after an application is removed. Start with a byte-verified restore to an empty
disposable directory. Connect the shared entity model. Handle replacement and
deletion last.

The acceptance sources are
[LIFE-2](../specifications/Lifecycle.md#life-2--back-up-and-restore-selected-data),
[Entities](../specifications/Entities.md), [D15](../decisions/D15.md), [D16](../decisions/D16.md) and
[#12](https://github.com/iDemetr/Strata/issues/12). This plan does not establish implementation or
verification.

## First delivery

Work on `feature/m4-backup` in a separate worktree. Preserve other worktrees and existing changes.
Deliver C# Core operations and a thin CLI using the existing plugin model. The minimum
delivery accepts manual paths and shared resource selections in Core.

- Accept explicit files and folders from multiple roots. Deduplicate overlapping selections without
  merging independent copies with equal bytes. Include `Cache/slot.sav` with the journal off.
- Write a self-contained ordinary ZIP with `manifest.json`, relative entries under distinct root
  IDs using `data/<root-id>/<relative-path>`, sizes and SHA-256. Store one representation of each source root, relative to a known system
  directory where possible and otherwise as its original absolute path. Source paths are hints,
  never write authorization.
- Publish only after writing to a temporary file outside selected trees and verifying the complete
  archive. Missing or unreadable selected files, changed sources, cancellation and verification
  failures abort the whole version with a useful error. Preserve earlier versions.
- Provide inspect and verify, then ordinary restore with an explicit destination override. Preview
  conflicts before writing. Let the user skip existing files or choose another destination. No
  in-place replacement in this delivery. Never implicitly overwrite or delete. Reject unsafe paths,
  traversal, redirects and collisions. Report unsupported links explicitly and stop rather than
  silently skipping their contents.
- Accept shared resource selections through a thin Core adapter. Reject unsupported resources
  and observation gaps, then recheck source paths. Do not create a second entity catalog.
- Prove a portable ZIP can be inspected, verified and restored without the Strata database. Use
  fictional files with duplicate names in different roots, Unicode, an empty file and a save in a
  cache. Compare bytes after removing sources from the isolated fixture. Corrupt archives must fail
  before destination writes.

Automatic discovery belongs to a separate engineering session. Its unknown game scenario should
suggest saves, settings, mods, diagnostics and cache as distinct roles, preserving evidence and
uncertainty. Defer advanced link handling, intelligent remapping, replacement and exact restore to
the full plan below. Minimum acceptance includes the entity adapter scenario.

## M4 scope

Select manual or discovered files and directories without mandatory application binding. Record
inventory and checksums without a journal. A backup survives uninstall and supports byte-verified
restoration in isolation. Registry resources, extra storage formats, M5 profiles, M6 cleanup and
WinUI remain outside M4. Built-in backup and discovery remain independent of Ludusavi.

## Entity integration

Use the shared `ResourceSelection` contract. `Subjects` carries entities
and facts, and `Items` carries resources. Inspect unsupported items, state and gaps. Recheck paths
before copying. The proposed Core boundary accepts manual paths or selections and builds a
`BackupPlan` containing roots, files, links, exclusions, protection and completeness. The entity
model owns membership and relationships. A new detector for editor settings and templates should
produce the same file resources as manual selection without changing ZIP code.

## Storage and source paths

Each ZIP version contains all selected data and can be restored independently. A proposed v1
manifest records snapshot ID, UTC time, roots, relative paths, empty directories, links, sizes,
hashes and exclusions. Entries use `data/<root-id>/<relative-path>` to prevent same-name collisions. Repeated data occupies space in
each version.

The approved source-path rule stores a portable system-directory-relative path where possible and
otherwise the original absolute path. Absolute paths can contain private information. Archive
entries remain relative. Never publish private paths or inventories in Git.

For the full plan, preview each link, its target and known size. Let the user save the link, include
target contents or exclude it before copying. Saving a link alone does not save target data. Do not
read an external target without explicit selection. Test two links to a directly selected directory,
unavailable targets, cycles and changed targets. Preserve independent copies with equal bytes.

## Restore choices

The full plan matches system directories to the current profile, volumes by identity after
drive-letter changes, and confirmed installation links to current locations. Show proposed
destinations and reasons. Ask the user to select when the volume is missing, a letter belongs to
another volume or multiple installations match. Reusing `VolumeTopology` and catalog evidence is a
proposed implementation. Always allow manual destination selection without a catalog.

Preview backup-only, disk-only, different and identical files without writing. Allow group choices
and per-file overrides. Ordinary restore leaves disk-only files intact. Exact restore may propose
removal only within fully captured directories and requires separate confirmation of the specific
list. Individually selected files, incomplete directories, excluded files and external link targets
cannot authorize deletion.

For saved link targets, the full plan allows recreating a link to a selected location or restoring
content as ordinary files or directories. A link-only backup cannot supply missing target content.
Preview the choice.

## Technical plan

The broader plan includes deferred discovery, link handling, remapping, replacement and exact restore.

## M4.1 — Verify a portable ZIP

Define `BackupPlan` and narrow format read/write operations in `Strata.Core/Backup`. Future formats
can share the same plan. The built-in ZIP plugin in `Plugins/Backup` operates on Core-provided
streams using `System.IO.Compression`, `System.Text.Json` and SHA-256. Core owns file access,
boundaries and authorization. Avoid adding a separate plugin framework for this slice.

Acceptance includes distinct same-name files, empty files, Unicode and `Cache/slot.sav`. Verify byte
equality after restoring without source files or a Strata catalog. Corruption must stop restore
before destination writes.

## M4.2 — Complete source selection and creation

Check resolved boundaries and file state during reads. Collapse overlaps and confirmed references to
the same resource. Stop for unresolved links before copying. Write beside the future ZIP outside
selected trees, reread and verify, then publish under a new name without replacing a previous
version. Abort on source changes, insufficient space, error or cancellation. A file copy does not
guarantee a consistent point-in-time snapshot of a running database.

Test cancellation, last-file failure, an archive inside a selected tree, changed link targets,
cycles and missing files. An explicit preflight exclusion is permitted. Never silently shrink the
selection after starting.

## M4.3 — Expose CLI and connect M4.0

Proposed commands are `backup plan`, `backup create`, `backup list`, `backup inspect`, `backup verify`, `restore plan` and `restore apply`. Read version lists from archive manifests in the
selected directory. Open a standalone ZIP directly. Provide results, errors and exit codes. A
complete unambiguous selection can be backed up in one command. Return required decisions for
ambiguous selections. Inspection does not mutate data.

The minimum delivery integrates the M4.0 adapter. Compare manual
and detector selections. Report unsupported resources and incomplete history. An old index cannot
prove current existence or completeness. Journal gaps do not require enabling the journal.

## M4.4 — Plan restore without writing

Validate manifest version, inventory, hashes and available space. Reject traversal, absolute ZIP
entry names, unsafe Windows names, duplicate entries and destination collisions. Bound extracted
entry counts and total bytes. Hashes detect corruption and do not authenticate the author.

Build a `RestorePlan` with destinations, mapping reasons, conflict choices and a separate removal
list. Bind confirmation to the archive, selected roots and destination state. Test changed drive
letters, a different account, two installations and a missing Strata catalog. Never write to an old
drive letter without confirmed identity or a user-selected destination.

## M4.5 — Apply ordinary and exact restore

Stage and verify files on the destination volume. Recheck plan, boundaries and destination state
before changes. Stop for a new preview on mismatch. Never write through existing redirects.

For explicit replacement, retain previous files temporarily and track progress independently of the
optional M3 journal. Attempt rollback of changes on failure. Preserve recovery material and report
incomplete rollback. Do not promise atomicity across volumes.

Perform exact-mode deletions last, individually and only from the separately confirmed list. Exclude
protected, changed, uncovered and external link target data. Report remaining differences when exact
matching is impossible.

Test declined deletion, failure after a first replacement, interruption between volumes, a directory
replaced by a link, a new file after preview and both `Assets` restore choices.

## M4.6 — Accept end-to-end scenarios

With journaling off, back up a fictional game including a cache save, change the original and
simulate uninstall in isolation. Inspect and verify the standalone ZIP. Restore selected files and
the complete selection and compare bytes. Also exercise a private project with multiple roots and
shared resources using fictional data. Minimum acceptance requires the M4.0 adapter scenario. A manual
run establishes only the independent slice.

Follow the [mandatory safety invariant](../../AGENTS.md#mandatory-safety-invariant). Use mocks for
pure logic and system effects. Pure file fixtures require a disposable sandbox with real boundaries
checked before and after link resolution. Native links, replacement, deletion and full runs require
a disposable Windows environment without host data. Never launch discovered applications or active
watchers on the owner's PC.

Check Core and CLI builds, the x64 solution, help and documentation. Record revisions, commands,
results and skipped checks. If isolation cannot be established, fail closed and report the gap. No
criterion is verified merely because a test exists.
