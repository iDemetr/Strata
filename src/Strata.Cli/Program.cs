using CORE.History;
using CORE.ConfigsAndPolicy;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.SystemWatcher;

const string usage = """
    Strata
      scan <корень коллекции> [--inspect <папка данных>]
      inspect <папка данных> [папки программ...]
      inspect <folder> --catalog <json>
      snapshot <collection> <history> [--root <collection> ...] [--catalog <json>]
      trace <папка данных> <файл истории.json>
      legacy-scan <новый файл отчёта>  (архивный обход системы)
      index watch <index> [--metadata] [--installers]
    """;
try
{
    CORE.Plugins.Configuration.PluginSettings.Initialize();
    if (FolderLinksCommands.Run(args)) return;
    if (BrowseCommands.Run(args)) return;
    if (CatalogCommands.Run(args)) return;
    if (PluginCommands.Run(args)) return;
    if (HistoryCommands.Run(args)) return;
    if (PassportCommands.Run(args)) return;
    if (args.Length >= 2 && args[0] == "index" && args[1] is "cards" or "inventory" or "inventory-report" or "watch")
    {
        var modules = CORE.Modules.ModuleRegistry.CreateBundled();
        var remaining = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--disable") { remaining.Add(args[i]); continue; }
            if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("--disable requires a module id.");
            if (!modules.SetEnabled(args[i], false)) throw new ArgumentException($"Unknown module: {args[i]}");
        }
        var required = args[1] switch
        {
            "watch" => new[] { CORE.Modules.ModuleRegistry.IndexMonitorModuleId },
            "cards" => new[] { CORE.Modules.ModuleRegistry.IndexedCardsModuleId },
            _ => new[] { CORE.Modules.ModuleRegistry.InventoryModuleId, CORE.Modules.ModuleRegistry.IndexedCardsModuleId }
        };
        foreach (var id in required)
            if (modules.Inspect(id)?.Enabled != true)
                throw new InvalidOperationException($"Module is disabled: {id}");
        var commandArgs = remaining.ToArray();
        if (IndexedCardCommands.Run(commandArgs, modules)) return;
        if (InventoryCommands.Run(commandArgs, modules)) return;
        if (MonitorCommands.Run(commandArgs, modules)) return;
    }
    if (IndexCommands.Run(args)) return;

    switch (args)
    {
        case [] or ["--help"] or ["-h"]:
            Console.WriteLine(usage);
            Console.WriteLine(PluginCommands.Help);
            Console.WriteLine(CatalogCommands.Help);
            Console.WriteLine(BrowseCommands.Help);
            Console.WriteLine(FolderLinksCommands.Help);
            Console.WriteLine(HistoryCommands.Help);
            Console.WriteLine(PassportCommands.Help);
            Console.WriteLine(IndexCommands.Help);
            Console.WriteLine(IndexedCardCommands.Help);
            Console.WriteLine(InventoryCommands.Help);
            Console.WriteLine(IndexChangeCommands.Help);
            Console.WriteLine(IndexJournalCommands.Help);
            Console.WriteLine(ReviewCommands.Help);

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
        case ["inspect", var directory, "--catalog", var catalog]:
            PrintInspection(directory, AppLibrary.FromCatalog(CatalogStore.Read(catalog)), true);
            break;
        case ["inspect", var directory, .. var applications]:
            if (applications.Any(p => p.StartsWith("--", StringComparison.Ordinal)))
                throw new ArgumentException("Expected application folders or --catalog <json>.");
            PrintInspection(directory, AppLibrary.FromApplicationFolders(applications), applications.Length > 0);
            break;
        case ["snapshot", var root, var history, .. var rootOptions]:
            var roots = new List<string> { root };
            string? snapshotCatalog = null;
            for (var i = 0; i < rootOptions.Length; i += 2)
            {
                if (i + 1 >= rootOptions.Length ||
                    rootOptions[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException(usage);
                if (rootOptions[i] == "--root")
                    roots.Add(rootOptions[i + 1]);
                else if (rootOptions[i] == "--catalog" && snapshotCatalog == null)
                    snapshotCatalog = rootOptions[i + 1];
                else
                    throw new ArgumentException(usage);
            }
            var delta = roots.Count == 1
                ? CollectionHistory.Update(root, history, snapshotCatalog)
                : CollectionHistory.UpdateRoots(roots, history, snapshotCatalog);
            Console.WriteLine($"Снимок №{delta.SnapshotCount} · Без изменений — {delta.Unchanged.Count}");
            foreach (var path in delta.Added)
                Console.WriteLine($"{(delta.IsBaseline ? "Обнаружено" : "Добавлено")} · {path}");
            foreach (var path in delta.Missing)
                Console.WriteLine($"Больше не обнаружено · {path}");
            if (delta.Missing.Count > 0)
                Console.WriteLine("Отсутствие в коллекции не доказывает удаление программы.");
            if (delta.IdentityChanges.Count > 0)
                Console.WriteLine("Snapshot totals count matching paths, not unchanged installations.");
            foreach (var change in delta.IdentityChanges)
            {
                Console.WriteLine($"Identity hint: {change.Kind}");
                foreach (var path in change.PreviousPaths)
                    Console.WriteLine($"  Previous: {path}");
                foreach (var path in change.CurrentPaths)
                    Console.WriteLine($"  Current: {path}");
            }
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
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException
    or InvalidDataException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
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
    foreach (var binding in report.Associations)
        Console.WriteLine($"Explicit link: {binding.ProductId} | {binding.Name} | {binding.Role} | {binding.FolderPath}");
    foreach (var installation in report.Installations)
        Console.WriteLine($"Registered installation scope: {installation.ProductId} | {installation.Name} | {installation.InstallationPath}");
    CatalogCommands.PrintAliasMatches(Console.Out, report.AliasHints);
}

static void RunLegacyScan(string output)
{
    var conf = new Config();
    foreach (var root in CORE.Plugins.Configuration.PluginSettings.Current.LegacyScanRoots)
        conf.SetCustomPath(root.Type, root.Path);

    var env = new SystemEnvironment(conf);
    var watcher = new SystemWatcher(conf, env);

    watcher.Refresh();
    using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
    writer.Write(watcher.Library.ToString());
}
