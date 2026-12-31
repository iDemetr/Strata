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
File backup is the M4 scope.
Registry support is separate and deferred.
The built-in model, discovery and backup MUST work independently of Ludusavi and contain
no Ludusavi-specific contracts.
Future integration is possible only through an optional, user-selected plugin.

Acceptance for [#12](https://github.com/iDemetr/Strata/issues/12) includes backup with
the journal off, including a `Cache/slot.sav` file.
Record the file inventory and checksums, and report and skip missing files.
Save each file once across overlapping or redirected paths.
A corrupt copy MUST fail verification.
The backup MUST survive uninstall and support a byte-verified restore to a disposable location.
Archive design, including ZIP/JSON and import, remains undecided.
Implementation and verification are pending.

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
