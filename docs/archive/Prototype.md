# Prototype verification record

These observations describe specific past runs. See [strata-verify](../../.agents/skills/strata-verify/SKILL.md)
for the current reproduction procedure.

## Recovery

In snapshot `ec142dd` (tag `last-manual-work`), Strata tried to determine which application owned each folder.
[The original architecture notes](Architecture.md) cover the system scanner.
`SystemWatcher.Refresh` built a library from installations before attaching detected
AppData folders in `AttachOnly` mode. Rebinding unidentified AppData folders was disabled.

The first Windows x64 build used SDK `10.0.400-preview.0.26322.102` and
`dotnet build Strata.slnx -p:Platform=x64`. It produced 45 warnings and no errors.
This run did not scan the machine. The original snapshot had no automated test project.

## Collection prototype

The original `DeepSearch` preferred publishers and resolved ties by insertion order.
The revised implementation compared publishers and products together and skipped automatic
binding on ties. A single fuzzy candidate remained eligible in `DeepSearch`.
The path benchmark below does not measure fuzzy ownership accuracy.

Empty synthetic files exercised discovery and `scan --inspect`.
This did not test real installation accuracy or the full `SystemWatcher` traversal.
The WinUI run covered direct path entry, search and refresh.
The host lacked Windows App SDK 1.8, so the unpackaged build included its runtime.

## Scanner comparison

After the OptionalRegex and Steam path fixes, a Release run of `DiscoveryComparisonTests`
produced the following results on immediate children.

| Scanner | Hits | Extra | Missed | Median time | Median allocation |
| --- | ---: | ---: | ---: | ---: | ---: |
| FileSystemScanner.ScanSource | 80 | 80 | 40 | 76.22 ms | 2693 KiB |
| ApplicationDiscovery | 120 | 0 | 0 | 20.11 ms | 566 KiB |

Each of six layouts appeared 40 times. The set covered a game with an updater,
an app with settings, a single executable, an installer with an uninstaller,
documents and an empty directory.
The benchmark compared paths before legacy model assembly and included set construction.
The medians cover five runs after warm-up. Allocation covers the measuring thread only.
This experiment cannot establish peak process memory, whole-disk performance or accuracy
on unknown software.
