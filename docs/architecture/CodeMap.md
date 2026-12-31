---
name: code-map
description: Trace Strata behavior from a client to its implementation.
genre: reference
mode: DocumentMode
status: live
---

# Strata code map

Follow the command handler into Core and inspect the matching tests before changing behavior.
Read the [safety invariant](../../AGENTS.md#mandatory-safety-invariant) before any verification.
On the owner's PC, inspect legacy scanner source without running the scan.
Find matching cases in [Strata.Core.Tests](../../tests/Strata.Core.Tests/).

CLI and WinUI call Core directly under [D1](../decisions/D1.md).
Discovery hypotheses and explicit catalog identity have separate boundaries under
[D8](../decisions/D8.md). Recognition does not authorize actions.

| Question | Entry point |
| --- | --- |
| How does manual backup work? | [BackupCommands](../../src/Strata.Cli/BackupCommands.cs), [BackupArchive](../../src/Strata.Core/Backup/BackupArchive.cs) and [ZIP module](../../src/Strata.Core/Plugins/Backup/ZipBackupModule.cs) |
| Which handler reads or writes a path? | [Program.cs](../../src/Strata.Cli/Program.cs) |
| How do CLI and WinUI discover products? | [ApplicationDiscovery.Discover and Browse](../../src/Strata.Core/Library/ApplicationDiscovery.cs) |
| How does the window load and filter products? | [MainWindow.LoadAsync and ApplyFilter](../../src/Strata.Desktop/MainWindow.xaml.cs) |
| How are roles and possible owners found? | [FolderInspector](../../src/Strata.Core/Logic/Detectors/FolderInspector.cs) and [AppLibrary.BestMatches](../../src/Strata.Core/Library/AppLibrary.cs) |
| Where do thresholds and conflicts apply? | [EntityRules](../../src/Strata.Core/Logic/Detectors/Rules/EntityRules.cs) and [DetectionEngine.Explain](../../src/Strata.Core/Logic/Detectors/DetectionEngine.cs) |
| How does history handle missing paths? | [CollectionHistory.Update and Trace](../../src/Strata.Core/History/CollectionHistory.cs) |
| How does the legacy system scan work? | [SystemWatcher.Refresh](../../src/Strata.Core/SystemWatcher/SystemWatcher.cs), [FileSystemScanner](../../src/Strata.Core/Logic/Scanners/FSScanner/FileSystemScanner.cs) and [DetectionRules](../../src/Strata.Core/Configuration/DetectionRules.cs) |
| Where does an index query go? | [IndexCommands.Run](../../src/Strata.Cli/IndexCommands.cs), [PathIndex.SearchFile](../../src/Strata.Core/Indexing/PathIndexStorage.cs) or [SearchInstallation](../../src/Strata.Core/Indexing/ScopedPage.cs) |
| How are plugins configured and selected? | [PluginSettings](../../src/Strata.Core/Plugins/Configuration/PluginSettings.cs), [ModuleRegistry](../../src/Strata.Core/Plugins/Contracts/ModuleRegistry.cs) |
| How does inventory become cards? | [InventorySources](../../src/Strata.Core/Plugins/Sources/InventorySources.cs), [IndexedCards](../../src/Strata.Core/Plugins/Library/IndexedCards.cs), [CLI inventory](../../src/Strata.Cli/InventoryCommands.cs) |
| How does monitoring recover? | [IndexMonitor](../../src/Strata.Core/Plugins/Monitoring/IndexMonitor.cs), [monitor sources](../../src/Strata.Core/Plugins/Monitoring/MonitorSource.cs) |
| How is installer evidence attached? | [InstallerConsent](../../src/Strata.Core/Plugins/Installations/InstallerConsent.cs), [passport evidence](../../src/Strata.Core/History/InstallerPassport.cs) |
| How does indexed evidence affect recommendations? | [IndexedRecognition.Evidence and Recommend](../../src/Strata.Core/Indexing/IndexedRecognition.cs) |

For contracts and investigation context, see the
[recognition specification](../specifications/RecognitionSpecification.md),
[storage semantics](../specifications/StorageSemantics.md) and
[coverage specification](../specifications/CoverageSpecification.md).
The [installation history guide](../guides/InstallationHistory.md) describes the
current commands. The [recognition plan](../plans/RecognitionPlan.md) and
[topology research](../research/RecognitionTopology.md) record work and evidence.
