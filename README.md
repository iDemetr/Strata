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

### Compare snapshots and trace possible owners

```powershell
dotnet run --project src/Strata.Cli -- snapshot "D:\Apps" "artifacts\apps.json"
dotnet run --project src/Strata.Cli -- trace "D:\Data\InkPad\Settings" "artifacts\apps.json"
```

Repeat `snapshot` after changing the collection.
One JSON file holds the capture times and full product paths for successful scans of one root.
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
