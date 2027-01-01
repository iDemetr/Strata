# Strata

[Knowledge map](docs/README.md) · [Product brief](docs/product/PROJECT.md) · [Test guide](tests/README.md)

Strata finds applications and games in a selected Windows folder and explains what their
data folders might contain. Discovery does not launch software or delete user data.

## Build and run

Use PowerShell at the repository root on Windows with the .NET 10 SDK and WinUI 3 build tools.
Read the [safety invariant](AGENTS.md#mandatory-safety-invariant) and
[test guide](tests/README.md) before verification.
The unfiltered test command requires a disposable VM without host data.
For individual checks, follow the isolation requirements in the test guide.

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

Without arguments the CLI prints help.

These examples use fictional paths. For tests that write files or launch
processes, use the isolation in [tests/README.md](tests/README.md)
and the [safety invariant](AGENTS.md#mandatory-safety-invariant). On the real PC,
limit discovery to authorized read-only program roots.
For a synthetic smoke test see [Smoke.cs](tests/scripts/Smoke.cs).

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

See [folder links](docs/guides/FolderLinks.md) for owner inspection, data search and corrections.

Use `index discover-data` to review candidates across a saved index, even without a
catalog. Filter to a copy or explicitly pick observed files for a resource selection
without copying them. See [entity selections](docs/guides/EntitySelections.md).

### Manual backup and restore

The first M4 delivery accepts explicit files and folders without an application
binding or file journal. Use a new ZIP path in an existing directory outside all selected folders.
These examples use fictional paths. Run write operations only in disposable
isolation with fictional data and verified path boundaries.

```powershell
dotnet run --project src/Strata.Cli -- backup create "D:\Backups\snapshot.zip" "D:\Game\Saves" "D:\Project\settings.json"
dotnet run --project src/Strata.Cli -- backup inspect "D:\Backups\snapshot.zip"
dotnet run --project src/Strata.Cli -- backup verify "D:\Backups\snapshot.zip"
dotnet run --project src/Strata.Cli -- backup restore "D:\Backups\snapshot.zip" "D:\Restore"
```

Restore previews file destinations under `<destination>/<root-id>/...`. Source paths
in the manifest are hints and never authorize writes. Add `--apply` to restore
after reviewing the preview. If files exist, choose another destination or add
`--apply --skip-existing` to leave them intact. Restore never replaces or deletes
existing files. Unsupported links and redirects stop the operation. Failed
creation does not publish a partial ZIP or replace an earlier version.

Use local drive paths. Archives are limited to 100,000 roots, 100,000 entries, 1 TiB of data and a 16 MiB manifest.
Restore requires a stable destination without concurrent changes. A write failure may
leave newly created files in place. Restore has no rollback.

Inspect reads the manifest and checks the inventory. Verify also checks file hashes.
The ZIP contains data, checksums and source-path hints that may reveal private
information. Keep it private. Checksums detect corruption and do not authenticate
the archive. Automatic discovery, link capture, smart destination mapping,
replacement and exact restore remain deferred.

## Task guides

Run examples from the repository root. Read the [safety invariant](AGENTS.md#mandatory-safety-invariant)
before using commands that inspect or write data.

### Recognition topology report

Generate private recognition reports and review their evidence in the
[report guide](docs/guides/RecognitionReports.md).

### Compare recognition runs

Compare a reviewed baseline with a new run using the
[comparison steps](docs/guides/RecognitionReports.md#compare-recognition-runs).

### Browse and edit the library

Browse copies and manage explicit catalog choices in the [library guide](docs/guides/Library.md).

### Bundled plugins

List and select [bundled plugins](docs/guides/Plugins.md#bundled-plugins).

### Local recognition packs

Load optional detector hints using the
[local pack guide](docs/guides/Plugins.md#local-recognition-packs).

## Compare snapshots and trace possible owners

See [installation history and passports](docs/guides/InstallationHistory.md#compare-snapshots-and-trace-possible-owners) for snapshot and trace commands.

## Search the local index

New path indexes use SQLite. The [index guide](docs/guides/Search.md) covers import
from legacy JSON, refresh and coverage diagnostics. Use
[`--metadata` and `index evidence`](docs/guides/Search.md#executable-and-shortcut-evidence)
to inspect version resources and shortcut references. Search reads the saved
index without scanning the selected roots. Installation-scoped results
describe path containment only. Use `index coverage` to inspect saved coverage,
and `index role` for a path-based file role hint. Neither establishes ownership
or permission to remove data. The [index guide](docs/guides/Search.md) explains scope,
stale observations and journal boundaries.

## Legacy scan safety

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

[Knowledge map](docs/README.md) · [Product brief](docs/product/PROJECT.md) · [Test guide](tests/README.md)
