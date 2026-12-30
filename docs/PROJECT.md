# Strata product brief

Strata helps Windows users understand what is on their disks, which applications own it
and what changed. The [current product](../README.md) works on a selected collection.
[Work items](../TASKS.md) and [technical decisions](../.agents/state/memory/DECISIONS.md)
have separate homes.

## Agreed direction

Combine disk monitoring, a library of applications and games including portable software,
maintenance, cleanup, backup and recovery in one fast, attractive and transparent tool
with plugin support.

The target is full disk coverage. Programs can live outside Program Files.
Their data can span user profiles and shared Windows locations.
From a folder, show its purpose, related applications and components, supporting evidence
and changes over time. From an application, show all its known data.
Before reinstalling Windows, the user should be able to save critical application
or system data in one action.

**Open question** — does system recovery also need a complete disk image?

## Target scenario

A test disk contains a game, an updater, saves, a cache, a portable editor and a shared
publisher folder. The user can navigate from folders to owners and back.
After a confirmed uninstall, retain history and offer to back up the saves.
Exclude shared data from cleanup. When the disk disconnects, show the program as unavailable.

## Design proposals to validate

- Use one local index with observation history for disk browsing and the library.
  Measure traversal time, memory, accessibility, recognition and ambiguity rates.
  Preserve manual corrections across rescans.
- For possible leftovers, show installation history, confirmation of disappearance
  and remaining associations. Saves may be valuable long after an uninstall.
- Use versioned rule packs for common software and C# providers for complex sources.
  Optional external maps may refine ownership, role, backup contents and exclusions.
  A plugin supplies facts or proposes classifications. A separate component controls actions.
- Use a configured profile for one-click backup. Record contents, versions and checksums.
  Report omissions and test recovery into a separate folder.
  Begin cleanup with a preview and reversible quarantine.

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
