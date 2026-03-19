using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleApp1;

internal static class Tokenizer
{
    /// <summary>
    /// Сложный паттерн для захвата окружения версии(мареков)
    /// </summary>
    static readonly string VersionEnv = 
        "(?:" +
            "^"     + "|" +     // Или версия с начала строки
            "[-._]" + "|" +     // Или разделители

            // Также маркером может служить v|ver|version|build,
            // которое может стоят посреди или в начале строки, включая разделители
            @"(?:^|[-._\s])(?:v|ver|version|build)[-._\s]*" + 
        ")";

    /// <summary>
    /// Опции на компиляцию и игнорирование капса
    /// </summary>
    static readonly RegexOptions RXOptionsCIC = RegexOptions.Compiled | RegexOptions.IgnoreCase;

    /// <summary>
    /// Детектор версии в классическом виде - 0.1.2.3.4 в произвольном месте строки
    /// </summary>
    static readonly Regex VersionRegex          = new(@$"{VersionEnv}*(\d+(?:[._]\d+)+\b)", RXOptionsCIC);
    /// <summary>
    /// Детектор мажорной версии, только если указана в конце строки
    /// </summary>
    static readonly Regex SingleVersionRegex    = new(@$"{VersionEnv}(\d+$)", RXOptionsCIC);

    /// <summary>
    /// 
    /// </summary>
    static readonly Regex SplitRegex = new(@"[.\-_=]+|(?<=\w)(?=\d)|(?<=\d)(?=\w)", RXOptionsCIC);

    internal static string[] Tokenize(string str)
    {
        str = StringNormalizationExtensions.Normalize(str);
        return SplitRegex.Split(str).Where(x => x.Length > 2).ToHashSet().ToArray();
    }

    internal static string[] TokenizeSpeed(string str)
    {
        str = StringNormalizationExtensions.Normalize(str);
        var res = str.Split([' ', '_', '.', '-', '='], StringSplitOptions.TrimEntries);
        return res;
    }

    internal static string NormalizeName(string name)
    {
        name = Regex.Replace(name, @"\d+(\.\d+)+", "");        
        name = name.Replace("-", " ").Replace("_", " ");
        return name.Trim();
    }

    internal static string[] SplitPath(string path)
    {
        return path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
    }

    internal static string GetPartPath(string path, int index)
    {
        var parts = SplitPath(path);
        return parts.Length > index ? (string)parts.GetValue(index) : "";
    }

    internal static Version ToVersion(string str)
    {
        var parts = str.Split('.');
        if (parts.Length == 1)
            return new Version(int.Parse(str), 0);
        if(parts.Length > 4)
            str = string.Join(".", parts[..4]);

        return new Version(str);
    }

    internal static bool TryGetVersion(string str, out string version, out string raw)
    {
        //str = StringNormalizationExtensions.Normalize(str);
        var match = VersionRegex.Match(str);
        if (!match.Success)
            match = SingleVersionRegex.Match(str);

        //if (match.Success)
        //    Debugger.Break();

        raw = match.Groups[0].Value;
        version = match.Groups[1].Success
        ? match.Groups[1].Value
        : match.Groups[0].Value;

        return match.Success && version != "64" && version != "86";
    }

    internal static string? ExtractVersion(IEnumerable<string> entries)
    {
        foreach (var e in entries)
        {
            var match = VersionRegex.Match(e);
            if (match.Success)
                return match.Value;
        }
        return null;
    }

}

// ─────────────────────────────────────────────────────────────────────────────
//  Хелпер: GetOrAdd для Dictionary
// ─────────────────────────────────────────────────────────────────────────────

internal static class DictionaryExtensions
{
    public static TValue GetOrAdd<TKey, TValue>(
        this Dictionary<TKey, TValue> dict, TKey key,
        Func<TKey, TValue> factory) where TKey : notnull
    {
        if (!dict.TryGetValue(key, out var value))
        {
            value = factory(key);
            dict[key] = value;
        }
        return value;
    }
}

public static class Similarity
{
    public static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        int intersection = a.Intersect(b).Count();
        int union = a.Union(b).Count();

        if (union == 0)
            return 0;

        return (double)intersection / union;
    }
}

internal class Helpers
{
    /// <summary>
    /// 
    /// </summary>
    /// <param name="patterns"></param>
    /// <param name="options"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    public static Regex BuildAnyPatternRegex(string[] patterns, RegexOptions options = RegexOptions.None)
    {
        if (patterns == null || patterns.Length == 0)
            throw new ArgumentException("Patterns array cannot be null or empty");

        // Экранируем спецсимволы в паттернах и объединяем через |
        string pattern = string.Join("|", patterns.Select(p => Regex.Escape(p)));

        return new Regex(pattern, options);
    }

    /// <summary>
    /// Предоставляет обёртку для захвата целового слова - будь до часть пути.
    /// </summary>
    /// <param name="target"></param>
    /// <returns></returns>
    public static string GetFileNamePattern(string target) => @$"(?:\\)*(.*{target}[^\\]*\b)";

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

    public static bool TryEnumerateFileSystemEntries(string path, string pattern, out IEnumerable<string>? result, SearchOption opt = SearchOption.AllDirectories)
    {
        result = null;
        try
        {
            result = Directory.EnumerateFileSystemEntries(path, pattern, opt);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Пропускаем директории без доступа
            Console.WriteLine("{0} Inaccessable.", path);
        }
        return false;
    }

    public static bool TryEnumerateDirectories(string path, string pattern, out IEnumerable<string>? result, SearchOption opt = SearchOption.AllDirectories)
    {
        result = null;
        try
        {
            result = Directory.EnumerateDirectories(path, pattern, opt);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Пропускаем директории без доступа
            Console.WriteLine("{0} Inaccessable.", path);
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

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="patterns"></param>
    /// <returns></returns>
    public static IEnumerable<string> EnumirateMath(string path, List<string>? patterns)
    {
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                return GetEntriesByAdvansedPattern(path, pattern);
            }
        }
        return Enumerable.Empty<string>();
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="patterns"></param>
    /// <returns></returns>
    public static int UniqMath(string path, List<string>? patterns)
    {
        var score = 0;
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                if (GetEntriesByAdvansedPattern(path, pattern).Any())
                    score++;
            }
        }
        return score;
    }
}
