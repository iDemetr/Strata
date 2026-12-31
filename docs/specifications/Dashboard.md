---
name: dashboard
description: Define the agreed Home dashboard visual baseline and acceptance criteria.
genre: reference
mode: DocumentMode
status: live
---

# Home dashboard

Home is the default PC control center.
[Concept 5](../product/Concept5.png) is the provisional visual baseline accepted in [D14](../decisions/D14.md).
The image uses fictional data and illustrative plugins.
It does not commit their content or establish implemented or verified UI behavior.

![Concept 5 Home dashboard](../product/Concept5.png)

## HOME-1 — Present a control center

Home MUST open as the default view and summarize PC state.
It MUST NOT open as a file manager.
Use a dark navy and turquoise default palette with a selectable palette.

## HOME-2 — Keep navigation and search accessible

Group the left navigation, including Favorites and Settings.
The navigation MUST end above the full-width status bar.
Pin integrated search at the top without a separate search strip.

## HOME-3 — Arrange readable summaries

Show four borderless load sparklines.
Keep storage, library and attention in separate, spaced panels.
Place space history and backup after those panels, followed by a wide, detailed changes table.
The layout must retain readable labels and values at the density shown in the concept.

## Validation

Review the rendered Home view against HOME-1 through HOME-3 using fictional data.
Visual acceptance and interaction checks remain unverified.
The [widget customization proposal](../plans/DashboardWidgets.md) remains open.
The roadmap is unchanged.
