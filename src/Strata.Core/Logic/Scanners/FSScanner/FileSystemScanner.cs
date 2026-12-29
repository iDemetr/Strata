
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Logic.Scanners.Readers;
using CORE.Logic.Detectors.Interfaces;
using CORE.ConfigsAndPolicy;
using CORE.ConfigsAndPolicy.Detectors;

namespace CORE.Logic.Scanners.FSScanner;

delegate List<DetectionResult> Scanner(string root, out List<DirectoryEvidence> notDetected);

internal class FileSystemScanner
{
    /// <summary>
    /// 
    /// </summary>
    internal Config Config { get; }

    /// <summary>
    /// 
    /// </summary>
    internal AppLibrary Library { get; }

    /// <summary>
    /// 
    /// </summary>
    AppScanner AppScanStrategy { get; init; }

    /// <summary>
    /// 
    /// </summary>
    DataScanner DataScanStrategy { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="conf"></param>
    internal FileSystemScanner(Config conf, AppLibrary library)
    {
        Config = conf;
        Library = library;

        var ASF = new RepoReaderFactory();
        ASF.SetScanner(WindowsAppsReader.Instance);
        ASF.SetScanner(SourceReader.Instance);
        //ASF.SetScanner(RepoFileReader.Instance); // TODO: Найти применение в другом месте. Конфликтует с SourceReader

        var DSF = new RepoReaderFactory();
        DSF.SetScanner(SourceReader.Instance);

        var ADE = new DetectionEngine();
        ADE.Register(DetectionRules.DetectorWindowsApp);
        ADE.Register(DetectionRules.DetectorSteamGame);
        ADE.Register(DetectionRules.DetectorEGSGame);
        ADE.Register(DetectionRules.DetectorGame);
        ADE.Register(DetectionRules.DetectorInstallDir);
        ADE.Register(DetectionRules.DetectorSDK);
        ADE.Register(DetectionRules.DetectorInstaller);
        ADE.Register(DetectionRules.DetectorUpdater);
        ADE.Register(DetectionRules.DetectorUninstaller);
        ADE.Register(DetectionRules.DetectorPortableApp);
        ADE.Register(DetectionRules.DetectorSingleApp);

        //var DDE = new DetectionEngine();
        //DDE.Register(DetectionRules.DetectorUpdater);
        //DDE.Register(DetectionRules.DetectorInstaller);
        //DDE.Register(DetectionRules.DetectorUninstaller);
        //DDE.Register(DetectionRules.DetectorSDK);
        //DDE.Register(DetectionRules.DetectorConfig);
        //DDE.Register(DetectionRules.DetectorJunk);
        //DDE.Register(DetectionRules.DetectorData);
        //DDE.Register(DetectionRules.DetectorMods);
        //DDE.Register(DetectionRules.DetectorSaves);
        //DDE.Register(DetectionRules.DetectorExecutables);

        AppScanStrategy = new(ASF, ADE, Config.MaxScanDepth);
        DataScanStrategy = new(DSF, Library, Config.MaxDataScanDepth);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repos"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> ScanSource(IEnumerable<string> repos, out List<DirectoryEvidence> notDetected)
    {
        return ScanMachine(repos, AppScanStrategy, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repos"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> ScanData(IEnumerable<string> repos, out List<DirectoryEvidence> notDetected)
    {
        return ScanMachine(repos, DataScanStrategy, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repos"></param>
    /// <param name="strategy"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    List<DetectionResult> ScanMachine(IEnumerable<string> repos, ScanStrategyBase strategy, out List<DirectoryEvidence> notDetected)
    {
        notDetected = [];
        var collection = new List<DetectionResult>();

        foreach (var dir in repos)
        {
            collection.AddRange(strategy.Scan(dir, out var tmp));
            notDetected.AddRange(tmp);
        }

        return collection;
    }

}
