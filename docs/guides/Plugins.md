---
name: plugins
description: Plugins.
genre: reference
mode: DocumentMode
status: live
---

# Plugins

Run commands from the repository root. Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) before verification.

Use disposable fictional data in isolation for commands that write catalogs or packs.
Launch examples require an isolated VM and a fictional dummy executable.

## Bundled plugins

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

## Local recognition packs

Load an explicitly selected JSON pack with `--pack` on `plugins` or `analyze`.
Repeat `--pack` for multiple files. Use the pack ID with `--disable` to disable
it for one invocation, in either option order. Each CLI pack file is limited to
1 MiB.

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
An optional `parentFile` requires a file with that literal name in the direct
parent directory of the matching folder. For example, add `"parentFile": "orbit.ini"`
to the rule above to require `orbit.ini` beside `Profiles`.
The name is limited to 128 characters and cannot contain wildcards or paths.
Indexed matching uses only fresh parent directory and file evidence. Without
parent context, including standalone `analyze`, the rule does not match.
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
Indexed cards also use active recognition packs supplied through the Core module
registry. Matching indexed folders can show unresolved hints without an executable.
Stale files are excluded from fresh evidence. Hints grant no authority and supply
no executable. The index commands also accept `--pack` for cards, inventory and
inventory reports. See [inventory and cards](IndexMonitoring.md#recognition-packs).
Packs are applied on demand and are not saved in observations. `watch` does not
accept packs.

## Plugin settings

For indexed detection and shared resource consumers, see [entity selections](EntitySelections.md).

Bundled C# modules are registered by capability in
[ModuleRegistry](../../src/Strata.Core/Plugins/Contracts/ModuleRegistry.cs).
The registry does not load external assemblies. The shipped
[defaults.json](../../src/Strata.Core/Plugins/Configuration/defaults.json)
is copied under `Plugins/Configuration` beside the application. It contains scan
limits, environment variable names, folder and artifact signals, profiles, legacy
detectors, and declarative application and artifact rules.

Settings are loaded once at startup and validated. Missing or invalid defaults
stop initialization. Restart the application to load changes. Scan depth limits and exclusion
patterns affect discovery and cannot establish complete volume coverage.
Configured application rules appear as the `configured-applications` pack.
Their optional `parentFile` follows the same matching rules as local packs.
Artifact rules describe candidate artifacts, not installation identities.

`scan.priorityFolders` controls traversal priority for all-volume indexing.
It does not select additional roots or exclude other folders.
`legacyScanRoots` supplies custom paths to the legacy scan configuration.
It does not select roots for `index build` or `index inventory`, which use
explicit roots or `--all-volumes`.

Explicit packs remain separate from the shipped settings. Folder patterns in
profiles are regular expressions, while application rule file patterns use
wildcards. The loader bounds sizes and rejects duplicate or unknown JSON
properties. See [PluginSettings](../../src/Strata.Core/Plugins/Configuration/PluginSettings.cs)
for validation and [module contracts](../../src/Strata.Core/Plugins/Contracts/ModuleContracts.cs)
for the capability hierarchy.

Core callers can use `ModuleRegistry.CreateBundledFromSettings(byte[] utf8Json)`
to validate a complete UTF-8 settings document and create a registry with those
settings. Pass that registry to `ApplicationDiscovery.Browse`, `FolderInspector.Inspect`,
or indexed cards, or use its `Suggest` method. Pass the same registry as
`modules` to `CollectionHistory.Update` or `CollectionHistory.UpdateRoots` to
record snapshots with the same recognition rules. Snapshot capture requires
the collection history module and an enabled candidate source. Disabling either
leaves the previous history untouched. Settings apply to that registry only.
The factory does not change global settings, persist the document or provide a UI.

## Local additions

The CLI and desktop also read an optional `Plugins/Configuration/additions.json`
beside `defaults.json` at startup. The application neither ships nor writes this
file. Use UTF-8 JSON with version 1. This example adds a launcher suffix,
two storage hints and an application rule for a fictional product.

```json
{
  "version": 1,
  "launchRanking": { "launcherSuffixes": ["Start-Hub"] },
  "storageRoles": { "saveExtensions": [".checkpoint"], "logExtensions": [".journalx"] },
  "applicationRules": [
    { "id": "orbit-profiles", "folder": "Profiles", "file": "*.profile", "role": "UserData", "owner": "Example Orbit" }
  ]
}
```

Additions append to `applicationRules`, `artifactRules`, `profiles`, `maintenancePairs`, the existing
arrays under `recognition`, `launchRanking`, `folders`, `storageRoles` and `environment`, and
`artifacts.packageExtensions`, `artifacts.nugetExtensions` and
`artifacts.pluginExtensions`. They cannot replace existing values. Each input
file and the merged document must be at most 256 KiB. Package, NuGet and
plugin extension lists must be disjoint even when case differs. Invalid settings or
duplicates in the merged settings stop startup. Remove or correct the additions
file and restart to recover.

Core callers can pass both UTF-8 documents to
`ModuleRegistry.CreateBundledFromSettings(byte[] utf8Json, byte[] additions)`.
The resulting registry uses the merged settings without changing global settings.

## Storage roles

The required `storageRoles` section in [defaults.json](../../src/Strata.Core/Plugins/Configuration/defaults.json)
defines file and folder hints for the index. Use literal names and single extensions
with a leading dot. Each list accepts 1–256 unique values, ignoring case.
When updating an older full settings file, copy this section from the bundled defaults.

With the example above, `index role` recognizes `Cache\slot.checkpoint.tmp` as a
save. The storage map excludes it from candidates and groups `run.journalx.2.gz`
under `.journalx`. Backup and resource media extensions also count as potential
personal content. A hint cannot establish ownership or authorize removal.
To preview local rules in Core, pass `registry.StorageRoles` to
`StorageRoles.Explain(path, rules)` or `StorageMap.Build(index, scope, rules)`.

## Recognition settings

The optional `installerCandidates` section controls suggestions for installer
tracking. `nameSubstrings` matches process names by substring and `exactNames`
matches the entire process name, without case sensitivity. If the section is
missing or both lists are empty, candidate enumeration is disabled. A match
never grants consent. Each launch requires separate operator confirmation
before tracking can start. See [monitoring](IndexMonitoring.md#monitoring).

The required `recognition` section in `defaults.json` contains `gameMarkers`,
`platformApis`, `technicalDirectories`, `architectures`, `supportDirectories`,
`binaryDirectories`, `interfaceDirectories` and `productFolderSuffixes`.
Each is a nonempty list of unique names, compared without case sensitivity.
Technical directory names and path segments are normalized by keeping letters
and digits and converting them to uppercase. For example, `Shared Tools` matches
`sharedtools`. Technical directory entries that normalize to an empty name or
duplicate another entry are rejected.

`binaryDirectories` and `architectures` describe conventional binary locations
and architecture context for launch hypotheses. `interfaceDirectories` describes
alternative interface locations. These hints cannot authorize launch or cleanup.
The shipped values are `"binaryDirectories": ["bin"]` and
`"interfaceDirectories": ["ui"]`. To customize them, edit the corresponding
keys in a copy of the complete settings file, for example
`"binaryDirectories": ["bin", "Binaries"]` and
`"interfaceDirectories": ["ui", "Interface"]`.
Use literal folder names without paths or wildcards. Names must be distinct
without case sensitivity across these two lists, `supportDirectories` and
`architectures`. Empty lists and overlapping names fail validation.

For product name comparisons, Strata removes one trailing word listed in
`productFolderSuffixes` (shipped value `portable`) after a space, dot, underscore
or hyphen. Each entry must contain only letters or digits. Add
`"recognition": { "productFolderSuffixes": ["Bundle"] }` to `additions.json`
to match `Editor v1.2-Bundle` with `Editor` while keeping `EditorBundle` intact.
The version suffix is evaluated after the word is removed. These comparisons
leave the recorded path and installation identity unchanged.

The required `maintenancePairs` array associates removal and setup names.
For example, add `"maintenancePairs": [{"uninstall":"Remove","setup":"Deploy"}]`
to `additions.json`. In one folder, `EditorRemove.exe` and `EditorDeploy.exe`
then count as maintenance tools. A matching `Editor.exe` supports an installation
hypothesis. The same rule recognizes `Remove Editor.exe` beside `Editor.exe`.
Neither case verifies an installation identity or authorizes removal.
Use 1 to 64 pairs in total. Each word must contain only letters or digits
and be unique across both fields, ignoring case.

The required `executablePatterns` section contains twelve .NET regular expressions.
Matching is case-insensitive and culture-invariant. These patterns supply filename
evidence and cannot authorize launching or cleanup.

| Key | Input |
| --- | --- |
| `utility` | Executable filename, including extension |
| `uninstaller` | Executable filename, including extension |
| `uninstallerPrefix` | Stem of a potential removal tool, also excluded as a product peer |
| `embeddedUninstall` | Part of a product stem such as `ExampleUninstaller` |
| `separatedUninstall` | Separate maintenance word that prevents the embedded-name exception |
| `bareUninstall` | Filename without extension |
| `version` | Directory name |
| `productVersionSuffix` | Trailing version including its separator in a product folder name |
| `shipping` | Executable filename, including extension |
| `updater` | Executable filename, including extension |
| `auxiliary` | Executable filename, including extension |
| `sourceMaintenance` | Filename without extension |

Each pattern must be nonblank, at most 256 characters, contain no control
characters and not match the empty string. Patterns use the .NET non-backtracking
engine with a 100 ms timeout. Unsupported constructs such as lookarounds and
backreferences are rejected.

To customize one rule, copy the shipped file, keep the other keys and edit only
the desired expression. Escape backslashes in JSON, for example
`"version": "^v?\\d+(?:[._-]\\d+){1,4}$"` in the JSON file.
Use anchors when the whole name must match. See
[ExecutablePatternSettings](../../src/Strata.Core/Plugins/Configuration/ExecutablePatternSettings.cs)
for validation and [DiscoverySignals](../../src/Strata.Core/Library/DiscoverySignals.cs)
for how matches combine with other evidence.

Older deployed version 1 configurations without `recognition`,
`maintenancePairs`, a complete `executablePatterns` or `launchRanking`, or without the required recognition
directory lists, `recognition.productFolderSuffixes`, `executablePatterns.productVersionSuffix`
or `launchRanking.launcherSuffixes`, fail validation.
When upgrading, use the new shipped file as the baseline and transfer any local
settings after reviewing the new sections. Keep a backup of the old configuration
and restart the application after updating the deployed file.

## Launch ranking settings

The required `launchRanking` section supplies names used to rank executable
hypotheses. The shipped values are in [defaults.json](../../src/Strata.Core/Plugins/Configuration/defaults.json).

| Key | Purpose |
| --- | --- |
| `architectureSuffixes` | Filename endings such as `x64` and `arm64` |
| `supportSuffixes` | Supporting process endings such as `helper` |
| `technicalNames` | Names that indicate technical context during PE corroboration |
| `utilitySuffixes` | Tool endings such as `console` |
| `interfaceSuffixes` | Interface endings such as `gui` |
| `shellSuffixes` | Shell endings such as `bash` and `cmd` |
| `launcherSuffixes` | Launcher endings such as `launcher` |

For example, set `"launcherSuffixes": ["Launcher", "Start-Hub"]` to recognize
`OrbitStartHub.exe` as a launcher in the Orbit folder. A single direct launcher
can suggest a product. Beside `Orbit.exe` it stays a possible component, and
the suffix alone cannot establish installation identity. Keep launcher endings
distinct from support, architecture, utility, interface and shell endings.
The auxiliary filename pattern still applies independently.

Filename suffixes are matched against normalized executable stems. Directory
architecture names come from `recognition.architectures` and describe location
context. Keep both lists in mind when changing naming conventions.
Competing product shells can remain tied for explicit selection.

PE (Portable Executable) product and original filename fields can corroborate
an existing hypothesis. They are self-reported metadata and do not establish
installation identity or authorize launching.
See [LaunchRanking](../../src/Strata.Core/Library/LaunchRanking.cs) and
[PeLaunchRanking](../../src/Strata.Core/Library/PeLaunchRanking.cs) for the ranking rules.

[PluginSettings](../../src/Strata.Core/Plugins/Configuration/PluginSettings.cs)
requires six nonempty lists of at most 256 names each. Names must pass validation
and be unique within each list, including after normalization.
Architecture, utility, interface and shell suffix groups cannot overlap after
normalization.
