
using System.Text.RegularExpressions;

namespace CORE.Helpers;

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

internal static class RXHelpers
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

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="patterns"></param>
    /// <returns></returns>
    public static IEnumerable<string> EnumirateMath(string path, List<string> patterns)
    {
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                return IOHelpers.GetEntriesByAdvansedPattern(path, pattern);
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
    public static int UniqMath(string path, List<string> patterns)
    {
        var score = 0;
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                if (IOHelpers.GetEntriesByAdvansedPattern(path, pattern).Any())
                    score++;
            }
        }
        return score;
    }
}
