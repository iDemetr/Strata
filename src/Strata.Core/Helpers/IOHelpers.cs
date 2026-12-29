using System.Diagnostics.CodeAnalysis;

namespace CORE.Helpers;

internal static class IOHelpers
{
    public static IEnumerable<DirectoryInfo> EnumerateDirectoriesSafe(DirectoryInfo dir, string filter = "*.*", SearchOption opt = SearchOption.TopDirectoryOnly)
    {
        var retval = Enumerable.Empty<DirectoryInfo>();

        try
        {
            retval = dir.EnumerateDirectories(filter, SearchOption.TopDirectoryOnly);
        }
        catch
        {
            Console.WriteLine("{0} Inaccessable.", dir.FullName);
        }

        if (opt == SearchOption.AllDirectories)
        {
            retval = retval.Concat(retval.SelectMany(x => EnumerateDirectoriesSafe(x, filter, opt)));
        }

        return retval;
    }

    public static bool TryEnumerateFileSystemEntries(string path, string pattern, [NotNullWhen(true)] out IEnumerable<string>? result, SearchOption opt = SearchOption.AllDirectories)
    {
        result = null;
        try
        {
            if (Directory.Exists(path))
            {
                result = Directory.EnumerateFileSystemEntries(path, pattern, opt);
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Пропускаем директории без доступа
            Console.WriteLine("ERROR: {0} Inaccessable.", path);
        }
        return false;
    }

    public static bool TryEnumerateDirectories(string path, string pattern, [NotNullWhen(true)] out IEnumerable<string>? result, SearchOption opt = SearchOption.AllDirectories)
    {
        result = null;
        try
        {
            if (Directory.Exists(path))
            {
                result = Directory.EnumerateDirectories(path, pattern, opt);
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Пропускаем директории без доступа
            Console.WriteLine("ERROR: {0} Inaccessable.", path);
        }
        return false;
    }

    public static bool TryEnumerateFiles(string path, string pattern, [NotNullWhen(true)] out IEnumerable<string>? result, SearchOption opt = SearchOption.AllDirectories)
    {
        result = null;
        try
        {
            if (Directory.Exists(path))
            {
                result = Directory.EnumerateFiles(path, pattern, opt);
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Пропускаем директории без доступа
            Console.WriteLine("ERROR: {0} Inaccessable.", path);
        }
        return false;
    }

    public static IEnumerable<string> GetEntriesByAdvansedPattern(string rootDirectory, string searchPattern)
    {
        // Разбираем паттерн на сегменты
        string[] patternSegments = searchPattern.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        int maxDepth = patternSegments.Length - 1;

        // Создаем очередь для обхода (путь, текущий уровень)
        var queue = new Queue<(string path, int depth)>();
        queue.Enqueue((rootDirectory, 0));

        while (queue.TryDequeue(out var x))
        {
            // Если достигли конца паттерна
            if (x.depth > maxDepth)
                continue;

            string pattern = patternSegments[x.depth];
            var items = Enumerable.Empty<string>();
            // Разделяем по | для альтернатив
            if (pattern.Contains('|'))
            {
                items = SearchAlternativies(x.path, pattern.Split('|'));
            }
            else if (x.depth == maxDepth)
            {
                if (TryEnumerateFileSystemEntries(x.path, pattern, out var dirs, SearchOption.TopDirectoryOnly))
                    items = dirs;
            }
            else
            {
                if (TryEnumerateDirectories(x.path, pattern, out var dirs, SearchOption.TopDirectoryOnly))
                    items = dirs;
            }

            // Это последний сегмент - возвращаем содержимое
            if (x.depth == maxDepth)
            {
                foreach (var entry in items)
                    yield return entry;
            }
            // Идем глубже
            else
            {
                foreach (var dir in items)
                    queue.Enqueue((dir, x.depth + 1));
            }
        }
    }

    public static IEnumerable<string> SearchAlternativies(string path, string[] searchPatterns)
    {
        foreach (string x in searchPatterns)
        {
            // Для каждого альтернативного паттерна
            var pattern = x.Trim();
            if (TryEnumerateFileSystemEntries(path, pattern, out var items, SearchOption.TopDirectoryOnly))
            {
                // Это последний сегмент - возвращаем содержимое
                foreach (var entry in items) yield return entry ?? "";
            }
            else break;
        }
    }
}