using CORE.History;
using CORE.ConfigsAndPolicy;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.SystemWatcher;

const string usage = """
    Strata
      scan <корень коллекции> [--inspect <папка данных>]
      inspect <папка данных> [папки программ...]
      snapshot <корень коллекции> <файл истории.json>
      trace <папка данных> <файл истории.json>
      legacy-scan <новый файл отчёта>  (архивный обход системы)
    """;
try
{
    switch (args)
    {
        case [] or ["--help"] or ["-h"]:
            Console.WriteLine(usage);
            break;
        case ["scan", _] or ["scan", _, "--inspect", _]:
            var library = ApplicationDiscovery.Discover(args[1]);
            Console.WriteLine($"Найдено программ и игр — {library.Products.Count}");
            foreach (var product in library.Products.Values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                var kind = product.Type == TypeEntity.Game ? "Игра" : "Программа";
                Console.WriteLine($"{kind} · {product.Name} — {product.Key}");
            }
            if (args.Length == 4)
                PrintInspection(args[3], library, true);
            break;
        case ["inspect", var directory, .. var applications]:
            PrintInspection(directory, AppLibrary.FromApplicationFolders(applications), applications.Length > 0);
            break;
        case ["snapshot", var root, var history]:
            var delta = CollectionHistory.Update(root, history);
            Console.WriteLine($"Снимок №{delta.SnapshotCount} · Без изменений — {delta.Unchanged.Count}");
            foreach (var path in delta.Added)
                Console.WriteLine($"{(delta.IsBaseline ? "Обнаружено" : "Добавлено")} · {path}");
            foreach (var path in delta.Missing)
                Console.WriteLine($"Больше не обнаружено · {path}");
            if (delta.Missing.Count > 0)
                Console.WriteLine("Отсутствие в коллекции не доказывает удаление программы.");
            break;
        case ["trace", var data, var source]:
            var trace = CollectionHistory.Trace(data, source);
            PrintRoles(trace.Folder);
            Console.WriteLine($"Последний снимок · {trace.SnapshotUtc:u}");
            if (trace.Observations.Length == 0)
                Console.WriteLine("В истории нет совпадений по имени.");
            foreach (var observation in trace.Observations)
            {
                var status = observation.InLatestSnapshot ? "В последнем снимке" : "Только в истории";
                Console.WriteLine($"{status} · {observation.Owner.Key} · {observation.LastSeenUtc:u}");
                Console.WriteLine($"  {observation.Owner.Reason} «{observation.Owner.Segment}»");
            }
            break;
        case ["legacy-scan", var output]:
            RunLegacyScan(output);
            break;
        default:
            Console.Error.WriteLine(usage);
            Environment.ExitCode = 2;
            break;
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
    or InvalidDataException or InvalidOperationException or NotSupportedException)
{
    Console.Error.WriteLine(ex.Message);
    Environment.ExitCode = 1;
}

static void PrintInspection(string directory, AppLibrary library, bool showOwners)
{
    var report = FolderInspector.Inspect(directory, library);
    PrintRoles(report);
    if (!showOwners)
        return;

    Console.WriteLine(report.Owners.Length switch
    {
        0 => "Совпадений с программами в библиотеке нет",
        1 => "Возможный владелец",
        _ => "Несколько возможных владельцев"
    });
    foreach (var owner in report.Owners)
        Console.WriteLine($"{owner.Key} — {owner.Reason} «{owner.Segment}»");
}

static void PrintRoles(FolderReport report)
{
    Console.WriteLine(report.Path);
    Console.WriteLine(report.Outcome switch
    {
        "Matched" => "Предполагаемое назначение",
        "Ambiguous" => "Неоднозначное назначение",
        _ => "Подходящих признаков нет"
    });
    foreach (var hint in report.Candidates)
        Console.WriteLine($"{hint.Role} [{hint.Detector}, {hint.Score:0.##}] — {string.Join(", ", hint.Reasons)}");
}

static void RunLegacyScan(string output)
{
    var conf = new Config();
    conf.SetCustomPath(ESourceType.ProgramsDir, "C:\\Programs");
    conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs");
    conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs\\portables");
    conf.SetCustomPath(ESourceType.GameDir, "C:\\Game");
    conf.SetCustomPath(ESourceType.GameDir, "D:\\Game");

    var env = new SystemEnvironment(conf);
    var watcher = new SystemWatcher(conf, env);

    watcher.Refresh();
    using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
    writer.Write(watcher.Library.ToString());
}
