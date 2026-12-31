---
name: installation-lifecycle
description: Define acceptance targets for installation tracking, backup and removal.
genre: reference
mode: DocumentMode
status: live
---

# Installation lifecycle requirements

These are agreed product targets from the [product brief](../product/PROJECT.md).
They define acceptance behavior independently of implementation or verification status.
The [coverage specification](CoverageSpecification.md#cov-6-history-and-reconciliation)
defines how to interpret incomplete observations.

## LIFE-1 — Track an installer only with consent

Extended tracking requires consent for each installer launch.
Without that consent, no extended tracking session starts.
Across accessible locations, attribute only actions of the installer and demonstrably
related processes. An unrelated process writing to the same folder must remain unattributed.

Application and folder history is kept by default.
Detailed file journaling is selective and time-limited.
An installation passport persists until the user deletes it.
See [D13](../decisions/D13.md) and [installation history](../guides/InstallationHistory.md).

## LIFE-2 — Back up and restore selected data

Backup is optional. A single action can save selected application data, personal folders
and supported Windows settings.
Users reinstall applications themselves and choose which saved data to restore.
Restoring selected data must not require restoring an entire disk or operating system.
Disk images and operating system recovery are outside scope.

For M4, users can select manually added or discovered files and directories through
standalone [datasets](Entities.md) without a mandatory application binding.
The [approved M4 plan](../plans/BackupPlan.md) remains the reference for the full scope.
The [first delivery](../plans/BackupPlan.md#first-delivery) targets the minimal
file-backup subset. Registry support is separate and deferred.
The built-in model, discovery and backup MUST work independently of Ludusavi and contain
no Ludusavi-specific contracts.
Future integration is possible only through an optional, user-selected plugin.

For the first delivery of [#12](https://github.com/iDemetr/Strata/issues/12), users MUST
be able to back up arbitrary manually selected files or directories with the journal off
and without an application binding, including `Cache/slot.sav`. A complete, valid selection
MUST support backup in one user action.

Each version MUST be one self-contained standard ZIP containing the inventory, checksums
and portable paths where available, with original paths otherwise. The first delivery
MUST deduplicate overlapping selections and explicitly reject unsupported redirects.
Full M4 MUST deduplicate approved redirected paths. Verify before publishing.
Any error, including an unavailable selected source, MUST fail the entire backup and
report why. Preserve prior copies on failure. Decide explicit exclusions before fixing
the selection. A missing selected source afterward is a failure.

A corrupt copy MUST fail verification. The backup MUST survive uninstall and support
a byte-verified restore to a disposable location. Ordinary restore MUST provide a
preview and user choices and MUST NOT implicitly delete or overwrite data.
Full exact restore is limited to fully covered directories and requires separate
confirmation. The full plan retains link choices and smart paths. Recognition is
handled in a separate session.
The ZIP slice accepts manual paths and shared resource selections in Core. The CLI exposes
manual paths. See the [test guide](../../tests/README.md#manual-backup-and-restore) for
checks. Advanced restore and automatic discovery remain outside this delivery.

## LIFE-3 — Separate normal uninstall from forced removal

Support normal uninstall and a separate, explicit forced removal of components owned
solely by the selected installation.
Shared, uncertain and personal data must remain protected even when backup is disabled.
A name, score or missing known owner is insufficient evidence for cleanup.
Removal of services and scheduled tasks follows M6.
See [storage semantics](StorageSemantics.md#sem-03-preserve-independent-copies-and-uncertainty).

## LIFE-4 — Preserve history when a program becomes unavailable

After a confirmed uninstall, retain history and offer to back up the saves.
When the disk disconnects, show the program as unavailable.
An offline disk or failed scan must not be reported as a confirmed uninstall.
See [COV-6](CoverageSpecification.md#cov-6-history-and-reconciliation) and
[D9](../decisions/D9.md).

## Validation

Follow the [mandatory safety invariant](../../AGENTS.md#mandatory-safety-invariant).
Use disposable isolation with fictional data or mocks for system actions.
Use fictional collections to check consent, attribution, selection and protection.
Verify backup contents with checksums and a restore to a disposable location.
These criteria do not establish that the workflows have been implemented or verified.
