
using CORE.Library;
using CORE.Logic.Indexer;
using CORE.Logic.AppAssembler;
using CORE.Logic.AppAssembler.Helpers;
using CORE.Logic.Scanners.FSScanner;
using CORE.ConfigsAndPolicy;

namespace CORE.SystemWatcher;

public class SystemWatcher
{
    /// <summary>
    /// Глобальный? конфиг модуля - где сканировать, как искать, как считать.
    /// Содержит большой набор правил
    /// </summary>
    internal Config Config { get; }

    /// <summary>
    /// 
    /// </summary>
    internal SystemEnvironment SystemEnvironment { get; }

    /// <summary>
    /// 
    /// </summary>
    public AppLibrary Library { get; } = new();

    /// <summary>
    /// Дополняет индексатор для ведения различной статистики по системе.
    /// </summary>
    internal SystemStat Stats { get; } = new();

    /// <summary>
    /// Индексатор файловой системы
    /// Может индексировать директории приложений или произвольные локации
    /// Хранит глобальный индекс всей системы.
    /// </summary>
    internal AppIndexer Indexer { get; }

    /// <summary>
    /// Отвечает за подготовительный этап - сканирование системы с целью поиска репозиторев приложений.
    /// </summary>
    internal SourceAggregation SourceAggregation { get; }

    /// <summary>
    /// Необходим для чтения файловой системы
    /// Может сканировать источники, репозитории и различные директории.
    /// </summary>
    internal FileSystemScanner FSScanner { get; }

    /// <summary>
    /// Отвечает за сборку приложения, на основе кандидатов и индексов
    /// </summary>
    internal AppBuilder AppBuilder { get; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="config"></param>
    public SystemWatcher(Config config, SystemEnvironment envairment)
    {
        Config = config;
        SystemEnvironment = envairment;
        FSScanner = new(Config, Library);
        Indexer = new(Stats, Config);
        AppBuilder = new(Indexer, Library);
        SourceAggregation = new(Config, envairment);
    }

    public void Refresh()
    {
        var allTime = DateTime.Now;
        Console.WriteLine("Preparing...");
        
        var sources = SourceAggregation.GetSources();
        var appData = SourceAggregation.GetAppData();

        Console.WriteLine("======================= Scan FS ======================");

        var start = DateTime.Now;
        // 244 vs 300 - windows apps only with executables
        // 337 vs 176 - windows apps soft search
        // 246 vs 277 - windows apps only with executables and advanced detectors
        var detections = FSScanner.ScanSource(sources, out var notDetected);
        Console.WriteLine($"... {DateTime.Now - start}");

#if DEBUG
        Console.WriteLine($"============================================================= Not detected: {notDetected.Count}");
        //Console.WriteLine(string.Join("\n", notDetected.Select(x => x.Path)));
        Console.WriteLine($"============================================================= Candidates: {detections.Count}");
        //Console.WriteLine(string.Join("\n", detections.Select(x => x.Evidence.Path)));
        //Console.WriteLine("=============================================================");
#endif

        Console.WriteLine("================ Application assembly ================");

        start = DateTime.Now;
        AppBuilder.Build(detections, BuildMode.Full);
        Console.WriteLine($"... {DateTime.Now - start}");

        Console.WriteLine("================ Application bonding ================");

        start = DateTime.Now;
        AppBuilder.Bonding(notDetected, out var remains);
        Console.WriteLine($"... {DateTime.Now - start}");

#if DEBUG
        Console.WriteLine($"============================================================= Remains: {remains.Count}");
        //Console.WriteLine(string.Join("\n", remains.Select(x=>x.Path)));
        //Console.WriteLine("=============================================================");
#endif

        Console.WriteLine("==================== Scan AppData ===================");

        start = DateTime.Now;
        detections = FSScanner.ScanData(appData, out var notDetected1);
        Console.WriteLine($"... {DateTime.Now - start}");

#if DEBUG
        Console.WriteLine($"============================================================= Not detected: {notDetected1.Count}");
        Console.WriteLine(string.Join("\n", notDetected1.Select(x => x.Path)));
        Console.WriteLine($"============================================================= Candidates: {detections.Count}");
        //Console.WriteLine(string.Join("\n", detections.Select(x => x.Evidence.Path)));
        //Console.WriteLine("=============================================================");
#endif

        Console.WriteLine("================== AppData assembly ==================");

        start = DateTime.Now;
        AppBuilder.Build(detections, BuildMode.AttachOnly);
        Console.WriteLine($"... {DateTime.Now - start}");

        Console.WriteLine("================== AppData bonding ==================");

        start = DateTime.Now;
        //AppBuilder.Bonding(notDetected1, out var remains1);
        Console.WriteLine($"... {DateTime.Now - start}");

#if DEBUG
        //Console.WriteLine($"============================================================= Remains: {remains1.Count}");
        //Console.WriteLine(string.Join("\n", remains1.Select(x => x.Path)));
        //Console.WriteLine("=============================================================");
#endif

        Console.WriteLine("==================== Drivers scan ===================");

        var scanDrivers = SystemEnvironment.GetDrivers();
        // TODO: Перед сканированием остальной истемы - нужен индекс обнаруженных приложений
        //FSScanner.ScanData();

        Console.WriteLine($"All Time {DateTime.Now - allTime}");
    }
}
