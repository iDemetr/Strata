---
name: dashboard-widgets
description: Proposed widget architecture and implementation sequence for the dashboard.
genre: reference
mode: DocumentMode
status: live
---

# Dashboard widgets

[Concept 5](../specifications/Dashboard.md) is the accepted visual baseline.
The widget design below is proposed. It does not change milestone scope.

## First delivery

Start with a fixed default dashboard using the same widget boundaries intended
for the editor. Storage illustrates adaptive content with totals in a 3×1 tile,
drives in 6×2, and trends or a breakdown in 8×3. Show offline drives as
unavailable and retain their last known information.

A hardcoded dashboard costs less initially but makes later customization depend
on extracting content and layout from the page. A small widget host adds
registration and layout work up front while keeping that extraction local.

## Proposed structure

Keep data and operations in Strata.Core without UI dependencies. Put widget
contracts in a separate UI layer. Desktop owns the widget registry, host,
layout editor, layout engine and persistence. Keep layout calculations in plain
C# for isolated tests.

Use a responsive 12-column grid. Widgets occupy whole columns and rows.
Define predictable displacement when a move or resize overlaps another widget.
On narrow windows, reflow widgets in reading order and preserve the saved
layout for wider windows.

The Настроить action enters editing mode. Users can drag, snap, resize, add,
remove and configure widgets, change their content or view, and reset the
layout. Persist widget instances, settings and positions as JSON.

## Catalog and extensions

Добавить виджет opens a searchable catalog with categories and previews.
Example categories and widgets include

| Category | Examples |
| --- | --- |
| System | CPU, GPU, RAM, network, uptime |
| Storage | Drives, growth, largest applications |
| Library | Favorites, recent launches, new applications |
| History | Recent changes, installs, removals |
| Maintenance | Updates, startup, alerts |
| Backup | Backups, schedule, status |
| Plugins | Widgets contributed by plugins |

Allow multiple instances with independent settings, such as drives C and D,
games and work, or today and month.

Plugins may contribute navigation entries, widgets and settings. Retain widget
placement and settings when a plugin is disabled so they can be restored when
it is enabled again. The extension contract and its limits remain open.

## Sequence and checks

| Work | Relative complexity |
| --- | --- |
| Grid, JSON persistence and basic add/remove | Low |
| Catalog, drag interaction and adaptive content | Medium |
| Collision handling, responsive reflow and animation | Higher |
| Third-party UI integration and lifecycle | Highest |

Verify that two instances retain different filters after restart, resizing
does not lose the saved wide layout, overlapping moves resolve consistently,
and disabling then enabling a plugin restores its widget settings. These are
proposed checks and have not been run.

Later, multiple workspaces could provide overview, monitoring, games and work
layouts. Import and export could transfer workspace configurations. These
remain proposals for separate scope review.
