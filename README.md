# Strata

Strata finds applications and games in a selected Windows folder and explains what their
data folders might contain. Discovery does not launch software or delete user data.

## Build and run

Use PowerShell at the repository root on Windows with the .NET 10 SDK and WinUI 3 build tools.
Read the [safety invariant](AGENTS.md#mandatory-safety-invariant) and
[strata-verify](.agents/skills/strata-verify/SKILL.md) before verification.
The full test suite is VM-only. All write or launch tests require the isolation
described there. Select only reviewed in-memory tests on the host.

```powershell
dotnet build Strata.slnx -p:Platform=x64
dotnet test tests/Strata.Core.Tests
```

To exercise the Desktop in an isolated VM, build with the Windows App SDK alongside the app. Do not use the running UI to test against personal data.

```powershell
dotnet build src/Strata.Desktop -p:Platform=x64 -p:WindowsPackageType=None
& ".\src\Strata.Desktop\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\Strata.Desktop.exe"
```

Select a collection folder or enter its full path.
For `D:\Apps\InkPad\InkPad.exe`, open `D:\Apps`.
Search by name or path, filter games and programs, or refresh the collection.

## CLI

These examples use fictional paths. For tests that write files or launch
processes, use the isolation in [strata-verify](.agents/skills/strata-verify/SKILL.md)
and the [safety invariant](AGENTS.md#mandatory-safety-invariant). On the real PC,
limit discovery to authorized read-only program roots.
To try the CLI without preparing folders, see the [synthetic smoke test](.agents/skills/strata-verify/SKILL.md).

```powershell
dotnet run --project src/Strata.Cli -- scan "D:\Apps"
dotnet run --project src/Strata.Cli -- scan "D:\Apps" --inspect "D:\Data\InkPad\Settings"
dotnet run --project src/Strata.Cli -- inspect "D:\Data\InkPad\Settings"
dotnet run --project src/Strata.Cli -- inspect "D:\Data\Editor\Settings" "D:\Apps\Editor" "D:\Portable\Editor"
```

`scan` discovers products in selected collections. Discovery examines product
folders, supported `bin` and `bin/x64` launch locations and known collection
containers. It ignores common maintenance executables and skips reparse points.
A read failure interrupts strict scans. Use `browse` for partial results and
reported issues. Engine and platform markers suggest a game. The resulting
library lives in memory for the duration of the command.

`inspect` uses the folder name and the names of files directly inside it.
Each matching group contributes 0.5 points per role regardless of file count.
Any subsequent application directories form an explicit library without installation checks.
Use `scan --inspect` for automatic discovery.

To suggest an owner, Strata tries the folder name and up to two parent segments.
It stops at the nearest matching name or alias and shows equally strong alternatives.
A prefix or edit-distance match alone is insufficient.

See [folder links](docs/FolderLinks.md) for owner inspection, data search and corrections.

### Recognition topology report

Refresh the local report with the standard program locations when a real
recognition check is authorized. The command performs a read-only scan of
program locations and writes private report files.

```powershell
dotnet run --project tools/RecognitionReport -- --standard
Start-Process .\docs\reports\latest.html
```

For selected program or game collections, repeat `--root` as needed.

```powershell
dotnet run --project tools/RecognitionReport -- --root "D:\Apps" --root "E:\Games"
```

The standard selection uses Program Files locations and existing conventional
game/program collections on fixed volumes. Select only authorized program
roots. Personal folders, profile roots and directory redirects are excluded.
The tool does not launch discovered files.

`docs/reports/latest.html` shows the latest recorded attempt. Check its
completeness and issues before interpreting the results.
`docs/reports/latest-complete.html` retains the most recent complete report
when one exists. Exit code 0 indicates a complete run, 1 indicates a partial
run or runtime failure, and 2 indicates invalid arguments.

Each dated run is stored under `docs/reports/runs/<UTC-id>/` as
`report.html`, `report.md`, `report.json` and `topology.jsonl`.
These files are private and ignored by Git. See
[recognition topology](docs/RecognitionTopology.md) for the evidence model and
limitations. The [recognition specification](docs/RecognitionSpecification.md)
records the agreed cases, and the [engineering plan](docs/RecognitionPlan.md)
links their planned implementation. Archived research remains reference material.

To refresh both the report and its private topology study, run this PowerShell
block from the repository root. A partial scan can publish a new latest report
with exit code 1. The block checks that a new report was published before
starting the study, so a failed scan cannot silently reuse the previous run.

```powershell
$latest = "docs/reports/latest.html"
$before = if (Test-Path $latest) { Get-Content $latest -TotalCount 1 } else { "" }
dotnet run --project tools/RecognitionReport -- --standard
$scanCode = $LASTEXITCODE
$after = if (Test-Path $latest) { Get-Content $latest -TotalCount 1 } else { "" }
if ($scanCode -notin 0, 1 -or !$after -or $before -eq $after) {
    throw "No new report was published. Study was not started."
}
if ($scanCode -eq 1) { Write-Warning "The new report is partial. Review its issues." }
dotnet run --project tools/TopologyStudy -- --latest
if ($LASTEXITCODE -ne 0) { throw "Topology study failed. Existing notes were preserved." }
Start-Process $latest
```

The study uses the latest published run and creates
`docs/reports/study/<UTC-id>.json`, `<UTC-id>.md` and
`<UTC-id>-review.md` locally. Existing files are preserved, including manual
review notes. A new run gets a separate review queue. Carry forward relevant
notes explicitly when comparing runs. Study errors return exit code 1.

### Compare recognition runs

Capture the baseline ID before starting a new scan. Keep the assessment and
review notes private. After publishing the new run, compare it with the
baseline using the ID captured earlier.

```powershell
$header = Get-Content docs/reports/latest.html -TotalCount 1
if ($header -notmatch '^<!-- StrataRecognitionReport:v1 run=(\d{8}T\d{9}Z-[a-f0-9]{8}) -->$') {
    throw "Invalid baseline pointer."
}
$beforeId = $Matches[1]
$baseline = Get-Content -Raw "docs/reports/runs/$beforeId/report.json" | ConvertFrom-Json
if (-not (Test-Path "docs/reports/study/$beforeId-assessment.json")) {
    throw "Complete the private baseline assessment first."
}
$rootArgs = @($baseline.roots | ForEach-Object { "--root"; $_.path })
dotnet run --project tools/RecognitionReport -- @rootArgs
$scanCode = $LASTEXITCODE
$afterHeader = Get-Content docs/reports/latest.html -TotalCount 1
if ($scanCode -notin 0, 1 -or $afterHeader -eq $header) {
    throw "No new report was published."
}
if ($scanCode -eq 1) { Write-Warning "The new run is partial." }
dotnet run --project tools/TopologyStudy -- --latest
if ($LASTEXITCODE -ne 0) { throw "Study failed." }
dotnet run --project tools/RecognitionCompare -- --before $beforeId --latest
if ($LASTEXITCODE -ne 0) { throw "Comparison failed." }
Start-Process docs/reports/comparison.html
```

The example reuses exactly the baseline roots. Their origins become explicit
in the new run, which the comparison records. Review access issues and coverage
before interpreting changes. A missing entry in a partial run does not establish
removal. After changing manual labels, rerun the comparison command to
reevaluate them. See the [comparison guide](tools/RecognitionCompare/README.md).

### Browse and edit the library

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

#### Search by another name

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

#### Shared folder example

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

#### Product cards and copies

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

### Bundled plugins

List the bundled modules and their enabled state, or analyze a folder with evidence
from each matching detector. An optional collection supplies possible owners.

```powershell
dotnet run --project src/Strata.Cli -- plugins
dotnet run --project src/Strata.Cli -- analyze "D:\Data\InkPad\Cache" --apps "D:\Apps"
dotnet run --project src/Strata.Cli -- suggest "D:\Data\InkPad\Cache"
dotnet run --project src/Strata.Cli -- monitor-sources
```

Use the module IDs printed by `plugins` to disable a module for one invocation.
Repeat --disable for each module to disable multiple modules. Unknown IDs produce an error.

```powershell
dotnet run --project src/Strata.Cli -- analyze "D:\Data\InkPad\Cache" --disable cache-suggestion
dotnet run --project src/Strata.Cli -- suggest "D:\Data\InkPad\Cache" --disable cache-suggestion
```

Disabling cache-suggestion suppresses its suggestions while leaving folder detection enabled. Analysis and suggestions read folder
metadata and do not modify files. Suggestions do not authorize cleanup.
`monitor-sources` lists registered enabled monitoring sources; it does not start
a watcher. Bundled modules are compiled C# components.

### Local recognition packs

Load an explicitly selected JSON pack with `--pack` on `plugins` or `analyze`.
Repeat `--pack` for multiple files. Use the pack ID with `--disable` to disable
it for one invocation, in either option order.

For example, save this fictional pack as `example-pack.json` in an isolated
workspace.

```json
{
  "id": "example-orbit",
  "apiVersion": 1,
  "rules": [
    {
      "id": "profiles",
      "folder": "Profiles",
      "file": "*.profile",
      "role": "UserData",
      "owner": "Example Orbit"
    }
  ]
}
```

The `folder` value is a literal folder name. The `file` pattern supports
`*` and `?` wildcards. Each rule requires an ID and a role. `owner` is optional.
Use a fictional folder with matching metadata for the following commands.

```powershell
dotnet run --project src/Strata.Cli -- plugins --pack example-pack.json
dotnet run --project src/Strata.Cli -- analyze "ExampleData/Orbit/Profiles" --pack example-pack.json
dotnet run --project src/Strata.Cli -- analyze "ExampleData/Orbit/Profiles" --disable example-orbit --pack example-pack.json
```

The report identifies the pack and rule, proposed role and owner, supporting
evidence and conflicts. A pack provides hints only and cannot authorize changes
to files. Unsupported API versions and invalid packs are rejected. Packs are read
only when explicitly supplied. The bundled outcome remains separate from pack hints.

### Compare snapshots and trace possible owners

Use these fictional paths only in an isolated environment with disposable data.

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\Apps" "artifacts\apps.json"
dotnet run --project src/Strata.Cli -- trace "D:\Data\InkPad\Settings" "artifacts\apps.json"
```

For a fixed set of collections, specify additional roots explicitly.

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\Apps" "artifacts\multi.json" --root "E:\Apps"
```

All roots must be available for a successful snapshot. Keep the same root set
for subsequent snapshots. Identity hints compare recorded evidence across
snapshots and may suggest a move, rename, replacement or ambiguity. They do
not prove installation identity or authorize actions.

Repeat `snapshot` after changing the collection.
One JSON file holds capture times, product paths and installation observations for the fixed set of roots. Observations include product type and executable names, lengths and modification times.
Data files are not copied. Catalog checks read executable contents to verify
their hashes. Keep this history private.
A missing product could have moved, changed names or acquired a different directory layout.
`trace` shows name matches in the latest and earlier snapshots and the last observation time.
It neither rescans the collection nor updates the history file.

For past explicit folder links, including after a confirmed external uninstall,
use `history owners <folder> <history>`. It reads the saved history and does
not require the folder to exist. Links appear when snapshots include the
catalog. See [installation history and passports](docs/InstallationHistory.md)
for recording external evidence, [inspecting relationships](docs/InstallationHistory.md#relationships-between-copies),
viewing passports and deleting a passport.
Deletion retains a marker that suppresses automatic recreation for the same
identity on rescan. A tentative identity may change and produce a new passport.

### Search the local index

New path indexes use SQLite. The [index guide](docs/Search.md) covers import
from legacy JSON, refresh and coverage diagnostics. Use
[`--metadata` and `index evidence`](docs/Search.md#executable-and-shortcut-evidence)
to inspect version resources and shortcut references. Search reads the saved
index without scanning the selected roots. Installation-scoped results
describe path containment only. Use `index coverage` to inspect saved coverage,
and `index role` for a path-based file role hint. Neither establishes ownership
or permission to remove data. The [index guide](docs/Search.md) explains scope,
stale observations and journal boundaries.

Without arguments the CLI prints help.
Do not run `legacy-scan` on the real PC. The separate `legacy-scan <new report file>` command can read the user profile and
additional paths on C and D. It is a system scan even if the output file already exists.

## Repository

| Area | Purpose |
| --- | --- |
| [Strata.Core](src/Strata.Core) | Discovery, library, history and folder analysis |
| [Strata.Cli](src/Strata.Cli) | Command-line interface |
| [Strata.Desktop](src/Strata.Desktop) | WinUI 3 library |
| [Tests](tests/Strata.Core.Tests) | Isolated xUnit fixtures |
| [Archive](docs/archive) | Historical design notes, experiments and synthetic benchmark results |

[Product goals](docs/PROJECT.md) · [Work board](TASKS.md) · [Agent guide](AGENTS.md)
