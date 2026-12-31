---
name: library
description: Browse and edit the library.
genre: reference
mode: DocumentMode
status: live
---

# Browse and edit the library

Run commands from the repository root. Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) before verification.

Use disposable fictional data in isolation for commands that write catalogs or packs.
Launch examples require an isolated VM and a fictional dummy executable.

Browse selected collections together. Discovery reads names and metadata in the
selected folders. Evidence may be insufficient or ambiguous. An installed status
is a heuristic based on an uninstaller, and a folder-runnable status suggests a
portable copy. Components and package, plugin and extension artifacts are shown separately.

```powershell
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --root "E:\Portable"
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --search "InkPad" --type Application
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --status FolderRunnable
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --ambiguous
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --component Updater
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --artifact NuGetPackage --search "InkPad"
```

Use `--explain` to compare a suggested user target with a possible principal
process. A catalog selection remains separate. These commands never start a
target or change a selection.

```powershell
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --search InkPad --explain
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --search InkPad --explain --pe
dotnet run --project src/Strata.Cli -- index recommend "index.sqlite" "D:\Apps\InkPad"
```

Higher scores reflect stronger name and location matches. Zero keeps an
alternative visible without recommending it. Equal leaders remain unresolved.
A service can be the principal process without a user target. Names and
locations give hypotheses only. A Steam or EOS API alone cannot establish
a game. A matching adjacent executable manifest is filename evidence only.

The optional `--pe` reads version resources from the displayed executable
candidates. Product, company, versions and original filename are self-reported.
Matching product and original filename fields can corroborate an eligible
candidate (+4) without resolving baseline ties or crossing a higher score
boundary. A distinctive trailing product stem can qualify a direct unresolved
candidate at score 10. Technical and maintenance candidates remain excluded.
`index recommend` reads only the saved index. Supply an absolute folder from
that index. It considers direct files and conventional nested locations such
as `bin`, `ui` and architecture folders. Missing coverage or stale launch
evidence can prevent a recommendation. No PE resources or shortcut targets
are read from indexed paths. Current saved PE fields follow the same ranking
rules. Current, unambiguous shortcut references can add two points to eligible
interactive candidates without resolving baseline ties or crossing a score
boundary. Conflicts remain visible and do not boost scores.

Artifact kinds include `WindowsPackage`, `PackageArchive`, `Plugin`,
`Extension` and `NuGetPackage`. Artifact results are separate from products.
`--artifact` selects one kind and can be combined with `--search` for names or
paths. Product filters cannot be combined with `--artifact`. Artifact detection
uses filenames and directory context and does not verify package contents.
If several rules match the same path, `browse` lists each suggested kind once
with its supporting evidence. Filtering by either kind still finds that path.
In `index cards`, each artifact instance lists its distinct `artifactKinds`.
An observed Windows package manifest set adds `WindowsPackage` to the folder
observation. These hints do not confirm an installation or a launch target.

Create a new catalog explicitly. Add a detected or missed copy by selecting its
folder and an executable relative to that folder. Each copy receives its own ID.
Use the ID printed by `catalog add` to edit that copy.

```powershell
dotnet run --project src/Strata.Cli -- catalog init "catalog.json"
$id = ((dotnet run --project src/Strata.Cli -- catalog add "catalog.json" "E:\Portable\InkPad" "InkPad.exe" | Select-Object -First 1) -split ' \| ')[0]
dotnet run --project src/Strata.Cli -- catalog edit "catalog.json" $id --name "InkPad Portable" --category Editors --tag writing --favorite toggle
dotnet run --project src/Strata.Cli -- catalog edit "catalog.json" $id --hidden on
dotnet run --project src/Strata.Cli -- catalog edit "catalog.json" $id --hidden off
dotnet run --project src/Strata.Cli -- catalog list "catalog.json"
dotnet run --project src/Strata.Cli -- browse --root "D:\Apps" --root "E:\Portable" --catalog "catalog.json" --favorites
```

Use disposable fictional paths in an isolated environment. Initialization never
replaces an existing file. `--tag` replaces the tag list with the supplied tags,
and `--clear-tags` removes them. `--exe` selects another relative executable.
The catalog stores the detected name separately from the display name. Edits
change only the catalog and never launch, move or delete a copy.

Several catalog copies can share a folder when they have distinct executable
targets. Add each copy with its own relative executable and retain its ID.
Settings, folder links and exclusions belong to that ID. A target already
bound to another copy cannot be added to a second one.

An alternate target belongs to the selected copy only after an explicit
catalog edit. Register it with `target-add`, then use `edit --exe` to select
it. The previous selection remains an alternate. Remove an unselected
alternate with `target-remove`. These commands verify executable hashes and
do not start the program.

```powershell
dotnet run --project src/Strata.Cli -- catalog target-add "catalog.json" $id "InkPadStudio.exe"
dotnet run --project src/Strata.Cli -- catalog edit "catalog.json" $id --exe "InkPadStudio.exe"
dotnet run --project src/Strata.Cli -- catalog target-remove "catalog.json" $id "InkPad.exe"
```

Launch is a separate, explicit action. In an isolated VM, use only a fictional dummy executable. The command starts the executable
recorded for the selected catalog ID with the copy folder as its working
directory. It passes no arguments and does not use a shell or select another
copy as a fallback. Missing or changed executables are rejected. The following
command starts the copy identified by `$id` above.

```powershell
dotnet run --project src/Strata.Cli -- catalog launch "catalog.json" $id
```

Browse does not rewrite the catalog. It applies metadata only when the selected
executable still has the recorded SHA-256 at the recorded path. A changed or
missing copy retains its catalog record. Register a replacement as a new copy
to avoid transferring the old settings. A replacement with identical executable
bytes at the same path cannot be distinguished. Catalog checks read the selected
executable to verify its hash. Keep the catalog private.

An explicit relink can retain the copy ID after a move. Select the destination
folder and confirm it with `--confirm`. The destination executable must match
the recorded hashes for the selected and alternate targets, and the old location must be reliably checkable and no
longer available as the recorded copy. An unavailable old location blocks
relinking. Matching bytes alone cannot establish that a copy moved.
Folder links and exclusions inside the old installation folder are rebased.
Links elsewhere retain their paths.

In an isolated fictional collection, use the ID printed by `catalog add` for
the following commands.

```powershell
dotnet run --project src/Strata.Cli -- catalog link "catalog.json" $id "ExampleData/InkPad/Saves" "Saves"
dotnet run --project src/Strata.Cli -- catalog exclude "catalog.json" $id "ExampleData/Shared"
dotnet run --project src/Strata.Cli -- catalog include "catalog.json" $id "ExampleData/Shared"
dotnet run --project src/Strata.Cli -- catalog unlink "catalog.json" $id "ExampleData/InkPad/Saves"
# After a confirmed move in the isolated collection
dotnet run --project src/Strata.Cli -- catalog relink "catalog.json" $id "ExampleApps/InkStudio" --confirm
```

An exclusion masks that folder and its descendants for the selected copy.
Other copies retain their own links. Catalog links are explicit choices and
never authorize deletion. Changes require an available, hash-checked copy.

Use `--hidden` to include hidden entries. Catalog-only browsing is also available
with `browse --catalog catalog.json`. Filters include `--category`, `--tag`,
`--favorites` and `--search`.

See [catalog examples](CatalogExamples.md) for aliases, shared folders and product cards.
