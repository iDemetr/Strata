using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace CORE.Library;

public class AppLibrary
{
    public sealed record FolderBinding(string ProductId, string Name, string InstallationPath, string FolderPath, string Role);
    private readonly List<FolderBinding> _bindings = [];
    public IReadOnlyList<FolderBinding> FolderBindings => _bindings;

    /// <summary>Build explicit associations from catalog records without probing their paths.</summary>
    public static AppLibrary FromCatalog(IEnumerable<CatalogEntry> entries)
    {
        var library = new AppLibrary();
        foreach (var entry in entries)
        {
            var id = entry.Id.ToString("N");
            library._products.Add(id, new Product(entry.DisplayName ?? entry.DetectedName, TypeEntity.Application, id));
            foreach (var folder in entry.Folders.Where(f => !CatalogStore.IsExcluded(entry, f.Path)))
                library._bindings.Add(new(id, entry.DisplayName ?? entry.DetectedName, entry.Path, folder.Path, folder.Role));
        }
        return library;
    }

    public FolderBinding[] BindingsFor(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return _bindings.Where(b => PathComparer.Equals(path, b.FolderPath) ||
            path.StartsWith(Path.EndsInDirectorySeparator(b.FolderPath) ? b.FolderPath :
                b.FolderPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    internal void AddBindings(string id, string name, string installation, IEnumerable<CatalogFolder> folders)
    {
        foreach (var folder in folders)
            _bindings.Add(new(id, name, installation, folder.Path, folder.Role));
    }

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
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

    // Explicitly selected application directories for a local inspection.
    public static AppLibrary FromApplicationFolders(IEnumerable<string> paths)
    {
        var library = new AppLibrary();
        foreach (var path in paths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            if (!folder.Exists || folder.Parent == null)
                throw new ArgumentException($"Недоступная папка приложения «{path}»");
            library._products.TryAdd(folder.FullName,
                new Product(folder.Name, TypeEntity.Application, folder.FullName));
        }
        return library;
    }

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

    public bool TryGetRelease(string key, [NotNullWhen(true)] out Release? release)
    {
        return _releases.TryGetValue(key, out release);
    }

    public bool TryGetArtifact(string key, [NotNullWhen(true)] out ArtifactBase? artifact)
    {
        return _artifacts.TryGetValue(key, out artifact);
    }

    // Compare publishers and products together. A tie must not depend on insertion order.
    internal LibMatch<ILogicEntity>[] BestMatches(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return [];

        var matches = LibraryMatcher.FindNamespace(key, _namespaces)
            .Select(m => new LibMatch<ILogicEntity>(m.Value, m.Strategy, m.Score))
            .Concat(LibraryMatcher.FindProduct(key, _products)
                .Select(m => new LibMatch<ILogicEntity>(m.Value, m.Strategy, m.Score)))
            .OrderBy(m => m.Score)
            .ThenBy(m => m.Value is Product p ? p.Key : m.Value.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return matches.TakeWhile(m => m.Score == matches[0].Score).ToArray();
    }

    public bool DeepSearch(string key, [NotNullWhen(true)] out ILogicEntity? item)
    {
        var matches = BestMatches(key);
        item = matches.Length == 1 ? matches[0].Value : null;
        return item != null;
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
