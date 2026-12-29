# Strata

Strata finds applications and games in a selected Windows folder and explains what their
data folders might contain. Discovery does not launch software or delete user data.

## Build and run

Use PowerShell at the repository root on Windows with the .NET 10 SDK and WinUI 3 build tools.

```powershell
dotnet build Strata.slnx -p:Platform=x64
dotnet test tests/Strata.Core.Tests
```

To run without installing an MSIX package, build with the Windows App SDK alongside the app.

```powershell
dotnet build src/Strata.Desktop -p:Platform=x64 -p:WindowsPackageType=None
& ".\src\Strata.Desktop\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\Strata.Desktop.exe"
```

Select a collection folder or enter its full path.
For `D:\Apps\InkPad\InkPad.exe`, open `D:\Apps`.
Search by name or path, filter games and programs, or refresh the collection.

## CLI

Use existing directories in place of these fictional paths.
To try the CLI without preparing folders, see the [synthetic smoke test](.agents/skills/strata-verify/SKILL.md).

```powershell
dotnet run --project src/Strata.Cli -- scan "D:\Apps"
dotnet run --project src/Strata.Cli -- scan "D:\Apps" --inspect "D:\Data\InkPad\Settings"
dotnet run --project src/Strata.Cli -- inspect "D:\Data\InkPad\Settings"
dotnet run --project src/Strata.Cli -- inspect "D:\Data\Editor\Settings" "D:\Apps\Editor" "D:\Portable\Editor"
```

`scan` finds at most one product per immediate subfolder with a qualifying executable.
It ignores common maintenance executables and skips subfolders marked as reparse points.
A read failure interrupts the scan. Engine and platform markers suggest a game.
The resulting library lives in memory for the duration of the command.

`inspect` uses the folder name and the names of files directly inside it.
Each matching group contributes 0.5 points per role regardless of file count.
Any subsequent application directories form an explicit library without installation checks.
Use `scan --inspect` for automatic discovery.

To suggest an owner, Strata tries the folder name and up to two parent segments.
It stops at the nearest matching name or alias and shows equally strong alternatives.
A prefix or edit-distance match alone is insufficient.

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

```powershell
dotnet run --project src/Strata.Cli -- plugins --pack examples/star-voyage.json
dotnet run --project src/Strata.Cli -- analyze "D:\Data\Star Voyage\Profiles" --pack examples/star-voyage.json
dotnet run --project src/Strata.Cli -- analyze "D:\Data\Star Voyage\Profiles" --disable star-voyage --pack examples/star-voyage.json
```

The [Star Voyage example](examples/star-voyage.json) uses a literal folder name
in `folder` and a filename pattern in `file`. The pattern supports `*` and `?`
wildcards. Each rule requires an ID and a role. `owner` is optional.

The report identifies the pack and rule, proposed role and owner, supporting
evidence and conflicts. A pack provides hints only and cannot authorize changes
to files. Unsupported API versions and invalid packs are rejected. Packs are read
only when explicitly supplied. The bundled outcome remains separate from pack hints.

### Compare snapshots and trace possible owners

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
File contents are never copied. Keep this history private.
A missing product could have moved, changed names or acquired a different directory layout.
`trace` shows name matches in the latest and earlier snapshots and the last observation time.
It neither rescans the collection nor updates the history file.

Without arguments the CLI prints help.
The separate `legacy-scan <new report file>` command can read the user profile and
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
