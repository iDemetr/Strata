---
name: strata-product-brief
description: Product direction, scope and research leads for Strata.
genre: reference
mode: DocumentMode
status: live
---

# Strata product brief

Strata helps Windows users understand what is on their disks, which applications own it
and what changed. The [current product](../../README.md) works on a selected collection.
See [technical decisions](../decisions/README.md) for design trade-offs and the
[glossary](Glossary.md) for product terms.
The [recognition specification](../specifications/RecognitionSpecification.md),
[storage semantics](../specifications/StorageSemantics.md) and
[coverage specification](../specifications/CoverageSpecification.md) define the
corresponding acceptance targets.

## Agreed direction

Bring disk monitoring, the application and game library, maintenance and backup
together in a fast, visually clear tool that explains its findings and actions.

The [approved roadmap](https://github.com/iDemetr/Strata/issues/44) starts with
bundled C# plugins and optional declarative rules. The first release covers M0–M6
through CORE and the CLI. This lets users validate the workflows before the final
WinUI design. Application relocation and organizing files by purpose are separate
stages after M6.

One local index serves disk search and the library across all accessible volumes.
Programs can live outside Program Files.
Their data can span user profiles and shared Windows locations.
From a folder, show its purpose, related applications and components, supporting evidence
and changes over time. From an application, show all its known data.
Users can edit the library and launch a specific copy. Keep their choices across
rescans without transferring them to another installation at the same path.

Keep application and folder history by default. Detailed file journaling is selective
and time-limited. Installation passports persist until deleted by the user.
Extended installer tracking requires per-launch consent.

Backup is optional and user-directed. Users reinstall applications themselves and
restore their chosen data. Disk images and operating system recovery are outside scope.
Support normal uninstall and explicit forced removal of exclusively owned components.
Protect shared, uncertain and personal data even when backup is disabled.
Removal of services and scheduled tasks follows M6.
The [lifecycle requirements](../specifications/Lifecycle.md) define the acceptance targets.

## Target scenario

A test disk contains a game, an updater, saves, a cache, a portable editor and a shared
publisher folder. The user can navigate from folders to owners and back.
After a confirmed uninstall, retain history and offer to back up the saves.
Exclude shared data from cleanup. When the disk disconnects, show the program as unavailable.

## Validation and proposals

Measure index coverage, freshness, memory use, recognition and ambiguity on
fictional collections. Verify backup contents with checksums and a restore to a
disposable location. Verify that a plugin hint alone cannot authorize an action.
The [optional proposals](https://github.com/iDemetr/Strata/issues/25) include
cleanup previews and reversible quarantine. They are outside milestone acceptance.

## Research leads

These are interests raised by the operator. Capabilities and licenses remain unverified.
Investigate each when a concrete task requires it.

| Reference | Question for Strata |
| --- | --- |
| Everything | How can a name or path index stay fast and current? |
| WizTree, TreeSize | How can recursive logical sizes and candidate hotspots be summarized safely? |
| Revo Uninstaller, BCUninstaller | How can installation history identify components and potential leftovers? |
| GameSave Manager, Ludusavi | How can save discovery and rules travel between machines? Study Ludusavi archive layout before designing backup. |
| Playnite, Hydra | How can a user browse a library visually, especially as in Hydra? |
| Reg Organizer, FluentCleaner | Which maintenance workflows help? Consider Winapp2 and Winapp3 as optional hints. |
| AnVir Task Manager, Autoruns | How can Strata notify users and reapply explicit bans when startup entries return? |
| UniGetUI | How can package records and update actions be unified across managers? |
