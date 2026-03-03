using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Scaners;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Indexer;

internal sealed class Indexer : IndexerBase
{
    internal Indexer(SystemStat systemStat, Config config) : base(systemStat, config)
    {
        MaxDepth = Config.MaxAppIndexerDepth;
        IngnoreEntries = new() { "cache", "stats", "dump" ,
            "localization", "local(?=es)", "translation", "lang",
            "config", "(log)s{0,1}"
        };
    }

    internal void Build(string path)
    {

    }

    internal IEnumerable<FileEntry> BuildIndex(string root)
    {
        var dirs = new Stack<string>();
        dirs.Push(root);

        while (dirs.TryPop(out var current))
        {
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current);
            }
            catch
            {
                continue; // access denied, etc.
            }

            foreach (var entry in entries)
            {
                FileAttributes attr;

                try
                {
                    attr = File.GetAttributes(entry);
                }
                catch
                {
                    continue;
                }

                if ((attr & FileAttributes.Directory) != 0)
                {
                    dirs.Push(entry);
                }
                else
                {
                    var info = new FileInfo(entry);

                    yield return new FileEntry
                    {
                        Path = entry,
                        Size = info.Length,
                        LastWriteTimeUtc = info.LastWriteTimeUtc,
                        Attributes = attr,
                        Extension = info.Extension
                    };
                }
            }
        }
    }

}

internal sealed class ShallowIndexer
{
    public DirectorySnapshot Build(string root, int maxDepth = 2)
    {
        var files = new List<string>();
        var dirs = new List<string>();

        void Traverse(string path, int depth)
        {
            if (depth > maxDepth)
                return;

            foreach (var dir in Directory.EnumerateDirectories(path))
            {
                dirs.Add(dir);
                Traverse(dir, depth + 1);
            }

            foreach (var file in Directory.EnumerateFiles(path))
                files.Add(file);
        }

        Traverse(root, 0);

        return new DirectorySnapshot(root, files, dirs);
    }
}

internal sealed class AppIndexer : IndexerBase
{
    internal AppIndexer(SystemStat systemStat, Config config) : base(systemStat, config)
    {
        MaxDepth = Config.MaxAppIndexerDepth;
        IngnoreEntries = new() { "cache", "stats", "dump",
            "localization", "local(?=es)", "translation", "lang", 
            "config", "(log)s{0,1}"
        };
    }

    internal void Build(List<Candidate> candidates)
    {
        foreach (var entry in candidates)
        {
            var path = entry.Path;
            var index = BuildLazyIndex(path, 3);
            if (!Indexes.TryAdd(path, index))
                Indexes[path] = index;
        }
    }

    internal Index BuildLazyIndex(string root, short maxDepth = 16)
    {
        maxDepth = Math.Min(maxDepth, MaxDepth);

        // Создаем корневой индекс
        Index rootIndex = new Index(Path.GetFileName(root),
            root, new()
        );

        // Очередь для обработки папок: храним кортеж (индекс, глубина)
        var dirs = new PriorityQueue<(string path, Index current), int>();
        dirs.Enqueue((root, rootIndex), 1);

        var lang_regex1 = new Regex(@"^[a-z]{2}-[a-z]{2}$", RegexOptions.Compiled);
        var lang_regex2 = new Regex(@"^[a-z][a-z]$", RegexOptions.Compiled);

        while (dirs.TryDequeue(out var item, out var depth))
        {
            var (path, current) = item;

            if (!Helpers.TryEnumerateFileSystemEntries(path, "*", out var childrens, SearchOption.TopDirectoryOnly))
                continue;

            foreach (var childPath in childrens)
            {
                var name = Path.GetFileName(childPath);
                var nameLower = name.ToLower();

                if (lang_regex1.IsMatch(nameLower) || lang_regex2.IsMatch(nameLower))
                    continue;

                // Токенизируем имя и добавляем в ChildNames текущего индекса
                var tokens = Tokenizer.Tokenize(name);
                current.ChildNames.UnionWith(tokens);

                // Рекурсивно добавляем новые токены
                var parent = current.Parent;
                while (parent is not null)
                {
                    parent.ChildNames.UnionWith(tokens);
                    parent = parent.Parent;
                }

                // Обновляем статистику
                SystemStat.Calculate(name);

                // Пропускаем игнорируемые элементы
                if (IngnoreEntries?.Any(x=> Regex.IsMatch(nameLower, x)) ?? false)
                    continue;

                var attr = FileAttributes.None;
                try { attr = File.GetAttributes(childPath); }
                catch (Exception e)
                {
                    //continue; // access denied, etc.
                }
                // Если это директория и не превысили максимальную глубину
                if (attr == FileAttributes.Directory && depth < maxDepth)
                {
                    // Создаем дочерний индекс для подпапки
                    var childIndex = new Index(name, childPath,
                        new HashSet<string>()
                    )
                    { Parent = current };

                    // Добавляем в список дочерних индексов текущей папки
                    current.Childs.Add(childIndex);

                    // Добавляем в очередь для дальнейшей обработки
                    dirs.Enqueue((childPath, childIndex), depth + 1);
                }                
            }
        }

        return rootIndex;
    }
}
