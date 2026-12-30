---
name: folderlinks
description: Folder links.
genre: reference
mode: DocumentMode
status: live
---

# Folder links

Use `links inspect` to examine a selected folder and `links data` to find
recognized data folders for a discovered product. Repeat `--apps` and
`--data` for additional collection and data roots. An inspect request without
`--data` uses the selected folder itself.

```powershell
dotnet run --project src/Strata.Cli -- links inspect "ExampleData/Star Voyage/Saves" --apps "ExampleApps"
dotnet run --project src/Strata.Cli -- links data "ExampleApps/Star Voyage" --apps "ExampleApps" --data "ExampleData"
dotnet run --project src/Strata.Cli -- links correct "ExampleData/Unrelated/Saves" "ExampleApps/Star Voyage" --apps "ExampleApps" --corrections "corrections.json"
```

Pass `--corrections corrections.json` on later inspect or data requests to
apply the saved correction. Corrections apply to the selected folder and its
descendants. A changed or unavailable main executable leaves the correction
unresolved. Executable path, size, modification time and SHA-256 are checked.
Older corrections without a hash remain unresolved. Repeat `links correct`
with the intended product to replace such a correction. A replacement with
identical bytes and metadata can still be indistinguishable. Corrections
provide navigation evidence and never authorize cleanup.

## Explicit links for a catalog copy

The [catalog](Library.md#browse-and-edit-the-library) stores folder choices
for one selected copy. Use the ID printed by `catalog add` or `catalog list`.
The following paths refer to an isolated fictional collection.

```powershell
dotnet run --project src/Strata.Cli -- catalog link "catalog.json" $id "ExampleData/InkPad/Saves" "Saves"
dotnet run --project src/Strata.Cli -- catalog exclude "catalog.json" $id "ExampleData/Shared"
dotnet run --project src/Strata.Cli -- catalog include "catalog.json" $id "ExampleData/Shared"
dotnet run --project src/Strata.Cli -- catalog unlink "catalog.json" $id "ExampleData/InkPad/Saves"
```

An exclusion masks the folder and descendants for that copy. Other copies
can retain their own links. These choices do not establish ownership or
authorize cleanup. Catalog links are separate from `links correct` navigation
corrections. To retain an ID after a confirmed move, use
`catalog relink <json> <id> <new-folder> --confirm` as described in the
[catalog guide](Library.md#browse-and-edit-the-library).

An exact product name in a path or containment within a discovered installation
can suggest an owner. Multiple products with the same name remain ambiguous.
Use repeated `--publisher <product-path> <publisher-name>` options to supply
explicit publisher associations. A shared publisher folder requires at least
two distinct associated products. No publisher is inferred from a name alone.

Data search visits the product directory and selected data roots to a depth of
five, with a limit of 10,000 directories. Directory redirects are skipped.
`TraversalLimited` reports a reached bound. Only recognized folder roles
appear in the result. Inspect reports unknown roles explicitly. Recognition
and ownership are hypotheses and do not authorize actions.
