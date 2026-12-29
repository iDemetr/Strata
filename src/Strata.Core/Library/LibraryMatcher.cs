using CORE.Helpers;

namespace CORE.Library;

// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
//  MatchResult — тип совпадения (для диагностики и логирования)
// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal enum MatchStrategy
{
    /// <summary>Точное совпадение нормализованного имени</summary>
    Exact,
    /// <summary>Совпадение по алиасу (точное или prefix)</summary>
    Alias,
    /// <summary>Один является префиксом другого</summary>
    PrefixNormalized,
    /// <summary>Запрос является префиксом алиаса</summary>
    AliasPrefix,
    /// <summary>Совпадение по расстоянию Левенштейна</summary>
    Levenshtein,
}

/// <summary>
/// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────<br/>
///  Distance — метрика точности, чем меньше — тем лучше:<br/>
///  <list type="bullet">
///    <item>Exact:             0</item>
///    <item>Alias exact:       1</item>
///    <item>Alias prefix:      разница длин нормализованных строк*10</item>
///    <item>PrefixNormalized:  разница длин нормализованных строк  (минимум 1)</item>
///    <item>Levenshtein:       edit distance * 100  (штраф — всегда хуже Prefix)</item>
///  </list>
/// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
/// </summary>
/// <typeparam name="T"></typeparam>
/// <param name="Value"></param>
/// <param name="Strategy"></param>
/// <param name="Score"></param>
internal record class LibMatch<T>(T Value, MatchStrategy Strategy, int Score = 0);

/// <summary>
/// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
///  <br/>Каскадный матчер: Exact → Alias → NormalizedExact → PrefixNormalized → Levenshtein.
///  <br/>AppLibrary остаётся тупым словарём — вся логика здесь.
///  <br/>
///  <br/>Симметричный prefix: A является префиксом B ИЛИ B является префиксом A.
///  <br/>При Levenshtein нескольких кандидатов с одинаковым расстоянием — возвращаем все.<br/>
/// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
/// </summary>
internal static class LibraryMatcher
{
    /// <summary>
    /// Минимальная длина для prefix-match — защита от ложных срабатываний на коротких строках
    /// Чем больше - тем меньше ложных срабатываний, но хуже результаты
    /// </summary>
    const int MinPrefixLength = 5;

    /// <summary>
    /// Максимальное расстояние Levenshtein для совпадения
    /// Больше 1 не рекомендуется - будет много ложных срабатываний.
    /// </summary>
    const int LevenshteinThreshold = 1;

    // ── Публичный API ─────────────────────────────────────────────────────────

    /// <summary>
    /// Ищет Namespace по имени. Возвращает список совпадений упорядоченных по стратегии.
    /// Пустой список → ничего не найдено.
    /// Несколько совпадений → вызывающий решает что делать (например при Levenshtein).
    /// </summary>
    public static IReadOnlyList<LibMatch<Namespace>> FindNamespace(string query, IReadOnlyDictionary<string, Namespace> namespaces)
    {
        return FindInternal(query, namespaces.Select(x => x.Value));
    }

    /// <summary>
    /// Ищет Product по имени в рамках конкретного Namespace.
    /// </summary>
    public static IReadOnlyList<LibMatch<Product>> FindProduct(string query, Namespace ns)
    {
        return FindInternal(query, ns.Products);
    }

    /// <summary>
    /// Ищет Product по имени во всей библиотеке (без привязки к Namespace).
    /// Используется когда Namespace ещё не определён.
    /// </summary>
    public static IReadOnlyList<LibMatch<Product>> FindProduct(string query, IReadOnlyDictionary<string, Product> products)
    {
        return FindInternal(query, products.Select(x => x.Value));
    }

    // ── Основной алгоритм ─────────────────────────────────────────────────────

    /// <summary>
    /// Ищет Product по имени во всей библиотеке (без привязки к Namespace).
    /// Используется когда Namespace ещё не определён.
    /// </summary>
    static IReadOnlyList<LibMatch<T>> FindInternal<T>(string query, IEnumerable<T> items) where T : ILogicEntity
    {
        var normalizedName = Tokenizer.NormalizeName(query);
        var normalizedQuery = Tokenizer.Normalize(normalizedName);

        var results = new List<LibMatch<T>>();

        foreach (var item in items)
        {
            var match = Score(query, normalizedName, normalizedQuery, item);
            if (match is not null)
                results.Add(match);
        }

        results.Sort((a, b) => a.Score.CompareTo(b.Score));
        return results;
    }

    // ── Score — вычисляет совпадение и дистанцию для одного кандидата ─────────

    /// <summary>
    /// 
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="query">Сырой запрос </param>
    /// <param name="normalizedName">Приведенный к DisplayName запрос</param>
    /// <param name="normalizedQuery">Строго нормализованный запрос</param>
    /// <param name="item">Кандидат на Math</param>
    /// <returns></returns>
    static LibMatch<T>? Score<T>(string query, string normalizedName, string normalizedQuery, T item) where T : ILogicEntity
    {
        // 1. Exact
        if (query.Equals(item.Name, StringComparison.OrdinalIgnoreCase) ||
            normalizedName.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
            return Make(item, MatchStrategy.Exact, 0);

        // 2. Alias exact
        foreach (var alias in item.Alliases)
        {
            if (alias == normalizedQuery || normalizedName == alias || alias == query)
                return Make(item, MatchStrategy.Alias, 1);
        }

        // 3. PrefixNormalized — симметричный
        var prefixDist = normalizedName.PrefixDistance(item.Name, MinPrefixLength);
        if (prefixDist is not null)
            return Make(item, MatchStrategy.PrefixNormalized, prefixDist.Value);

        // 4. Alias prefix
        foreach (var alias in item.Alliases)
        {
            var aliasPrefixDist = normalizedQuery.PrefixDistance(alias, MinPrefixLength);
            if (aliasPrefixDist is not null)
                return Make(item, MatchStrategy.AliasPrefix, aliasPrefixDist.Value * 10);
        }

        // 5. Levenshtein — последний резерв
        var leven = query.GetLevenshtein(item.Name, LevenshteinThreshold);
        if (leven <= LevenshteinThreshold)
            return Make(item, MatchStrategy.Levenshtein, leven * 100);

        return null;
    }

    static LibMatch<T> Make<T>(T value, MatchStrategy strategy, int distance) => new(value, strategy, distance);

}