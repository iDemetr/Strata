---
name: catalogexamples
description: Catalog examples.
genre: reference
mode: DocumentMode
status: live
---

# Catalog examples

Run commands from the repository root with disposable fictional data in isolation.
Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) and the
[library guide](Library.md#browse-and-edit-the-library) first.

## Search by another name

Use the installation ID from `catalog list` to record an alternate name and
its source. The following example uses a fictional launcher name.

```powershell
dotnet run --project src/Strata.Cli -- catalog alias-add "catalog.json" $id "Orbit" "Launcher menu"
dotnet run --project src/Strata.Cli -- browse --catalog "catalog.json" --search "orb"
dotnet run --project src/Strata.Cli -- inspect "ExampleData/Orbit/Saves" --catalog "catalog.json"
dotnet run --project src/Strata.Cli -- catalog alias-remove "catalog.json" $id "Orbit" "Launcher menu"
```

Search matches part of an alias without regard to case. Inspection compares
whole names of the selected directory and its two nearest parents, respecting
each copy's exclusions. Both commands show the source and installation ID.
`Alias match` identifies a recorded name. `Alias hint` comes from the
installation folder name and can change on relink. Shared aliases keep every
matching copy separate and grant no ownership. Removal matches the alias
case-insensitively and the source with its original capitalization.

## Shared folder example

In an isolated fictional collection, suppose `ExampleApps/Suite` contains
`Editor.exe`, `EditorAlt.exe` and `Player.exe`, and `ExampleData/Common` contains
shared settings. Create a new catalog and retain the distinct IDs printed by
the two adds.

```powershell
dotnet run --project src/Strata.Cli -- catalog init "example-catalog.json"
$editor = ((dotnet run --project src/Strata.Cli -- catalog add "example-catalog.json" "ExampleApps/Suite" "Editor.exe" | Select-Object -First 1) -split ' \| ')[0]
$player = ((dotnet run --project src/Strata.Cli -- catalog add "example-catalog.json" "ExampleApps/Suite" "Player.exe" | Select-Object -First 1) -split ' \| ')[0]
dotnet run --project src/Strata.Cli -- catalog link "example-catalog.json" $editor "ExampleData/Common" "Settings"
dotnet run --project src/Strata.Cli -- catalog link "example-catalog.json" $player "ExampleData/Common" "Settings"
dotnet run --project src/Strata.Cli -- catalog target-add "example-catalog.json" $editor "EditorAlt.exe"
dotnet run --project src/Strata.Cli -- catalog edit "example-catalog.json" $editor --exe "EditorAlt.exe"
dotnet run --project src/Strata.Cli -- catalog list "example-catalog.json"
dotnet run --project src/Strata.Cli -- browse --catalog "example-catalog.json"
dotnet run --project src/Strata.Cli -- inspect "ExampleData/Common" --catalog "example-catalog.json"
```

In the list and browse output, check both IDs, the selected executable and
the linked folder and role for each copy. Inspection prints both explicit
links. The editor retains `Editor.exe` as an alternate until removed with
`catalog target-remove`. These links record choices and do not authorize cleanup.

## Product cards and copies

Create a card and explicitly assign available catalog copies to it. Names alone
never group copies. Each copy keeps its catalog ID, settings, folder links,
passport and selected executable. The version is an optional user-supplied label.
It is shown as unknown until supplied and is not an observed file version.
The label and card association are stored in the catalog. Existing history
snapshots and observed passport versions are not rewritten.

For an isolated fictional catalog, use the IDs printed by the catalog commands.

```powershell
dotnet run --project src/Strata.Cli -- catalog product-create "catalog.json" "Example Editor" Application
dotnet run --project src/Strata.Cli -- catalog product-assign "catalog.json" $firstCopyId $productId --confirm
dotnet run --project src/Strata.Cli -- catalog product-assign "catalog.json" $secondCopyId $productId --confirm
dotnet run --project src/Strata.Cli -- catalog version "catalog.json" $firstCopyId "1.0"
dotnet run --project src/Strata.Cli -- catalog product-list "catalog.json"
dotnet run --project src/Strata.Cli -- browse --catalog "catalog.json" --products
dotnet run --project src/Strata.Cli -- catalog product-unassign "catalog.json" $firstCopyId --confirm
```

Use `catalog version-clear` to remove the user version label. Use
`catalog product-edit` to change a card name or kind. Supported kinds are
`Application`, `SystemComponent` and `Runtime`. System components and runtimes
are omitted from browse by default. Add `--system` to include them again.
This filter applies to confirmed catalog rows only. Unresolved discovery
observations remain visible because they cannot safely be assigned to a card.
The separate `--hidden` option includes copies marked hidden by the user.
Ungrouping changes the card association and preserves the copy and its passport.
