
using System.Text;

using CORE.SystemWatcher.Applications.Assembly;

namespace CORE.SystemWatcher.Applications;

public class AppLibrary
{
    // ── Состояние ─────────────────────────────────────────────────────────────

    readonly Dictionary<string, Namespace> _namespaces = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Product> _products = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Release> _releases = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ArtifactBase> _artifacts = new(StringComparer.OrdinalIgnoreCase);

    // ── Публичные результаты ──────────────────────────────────────────────────

    public IReadOnlyDictionary<string, Namespace> Namespaces => _namespaces;
    public IReadOnlyDictionary<string, Product> Products => _products;
    public IReadOnlyDictionary<string, Release> Releases => _releases;
    public IReadOnlyDictionary<string, ArtifactBase> Artifacts => _artifacts;

    // ── Конструктор ───────────────────────────────────────────────────────────
    internal AppLibrary() { }

    internal void Append(string key, Namespace value)
    {
        _namespaces.Add(key, value);
    }

    internal void Append(string key, Product value)
    {
        _products.Add(key, value);
    }

    internal void Append(string key, Release value)
    {
        _releases.Add(key, value);
    }

    internal void Append(string key, ArtifactBase value)
    {
        _artifacts.Add(key, value);
    }

    public bool TryGetNamespace(string key, out Namespace ns)
    {
        ns = _namespaces.FirstOrDefault(kvp =>
            kvp.Key == key || kvp.Value.Alliases.Contains(key)
        ).Value;

        return ns is not null;
    }

    public bool TryGetApp(string key, out Product product)
    {
        product = _products.FirstOrDefault(kvp =>
            kvp.Key == key || kvp.Value.Alliases.Contains(key)
        ).Value;

        return product is not null;
    }

    public bool TryGetRelease(string key, out Release release)
    {
        return _releases.TryGetValue(key, out release);
    }

    public bool TryGetArtifact(string key, out ArtifactBase artifact)
    {
        return _artifacts.TryGetValue(key, out artifact);
    }

    public bool DeepSearch(string key, out ILogicEntity item)
    {
        //try
        //{
            if (DeepSearchConflictResolver(LibraryMatcher.FindNamespace(key, _namespaces), out var ns))
            {
                item = ns;
                return true;
            }
            if (DeepSearchConflictResolver(LibraryMatcher.FindProduct(key, _products), out var prod))
            {
                item = prod;
                return true;
            }
        //}
        //catch (Exception)
        //{
        //    throw;
        //}

        item = null;
        return false;
    }

    /// <summary>
    /// FindInternal уже возвращает IReadOnlyList отсортированный по Distance.
    /// Берём первый (наименьшее Distance = наиболее точное совпадение).
    /// Если первые несколько имеют одинаковый Distance — берём первый из них
    /// (дальнейший disambiguation на усмотрение вызывающего).
    /// </summary>
    bool DeepSearchConflictResolver<T>(IReadOnlyList<LibMatch<T>> matches, out T item) where T : class, ILogicEntity
    {
        if (matches.Count == 0)
        {
            item = null;
            return false;
        }

        item = matches[0].Value;
        return true;

        //// Fuzzy поиск через матчер
        //if (matches.Count() == 1)
        //{
        //    // Единственное совпадение — используем
        //    item = matches.First().Value;
        //    return true;
        //}
        //else if (matches.Any())
        //{
        //    // Несколько кандидатов — берём с наибольшей стратегией (меньший enum = лучше)
        //    // При равенстве — первый. Вызывающий может расширить логику позже.
        //    item = matches.MinBy(m => m.Distance).Value;
        //    return true;
        //}

        //item = null;
        //return false;
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var app in _namespaces)
        {
            sb.AppendLine(app.Value.ToString());
        }
        return sb.ToString();
    }
}
