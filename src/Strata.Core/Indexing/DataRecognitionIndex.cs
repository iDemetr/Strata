using CORE.Entities;
using CORE.Library;
using CORE.Modules;

namespace CORE.Indexing;

public static partial class PathIndex
{
    /// <summary>Read a bounded, read-only projection for one installation.</summary>
    public static EntityGraph ReadRecognitionGraph(string path, string installationId, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null)
    {
        var plan = RecognitionProjection(installationId, modules, catalog, evidence, selections);
        var count = 0;
        var bounded = new EntryProjection(plan.Observe, e =>
        {
            if (!plan.Retain(e)) return false;
            if (++count > RecognitionLimit)
                throw new ArgumentException("Recognition scope exceeds the limit. Use a smaller collection.");
            return true;
        });
        var document = ReadProjection(path, bounded);
        return modules.BuildEntities(BoundRecognition(document, plan), selections, catalog, evidence);
    }

    public static EntityGraph ProjectRecognitionGraph(PathIndexDocument document, string installationId, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null)
    {
        var plan = RecognitionProjection(installationId, modules, catalog, evidence, selections);
        return modules.BuildEntities(BoundRecognition(document, plan), selections, catalog, evidence);
    }

    private const int RecognitionLimit = 25000;

    private static PathIndexDocument BoundRecognition(PathIndexDocument document, EntryProjection plan)
    {
        var entries = document.Entries.Where(plan.Retain).Take(RecognitionLimit + 1).ToArray();
        if (entries.Length > RecognitionLimit)
            throw new ArgumentException("Recognition scope exceeds the limit. Use a smaller collection.");
        return document with { Entries = entries, Journal = null };
    }

    private static EntryProjection RecognitionProjection(string id, ModuleRegistry modules, ProductCatalog? catalog,
        ProductDataEvidence? evidence, UserSelections? selections)
    {
        if (evidence != null) ProductData.Validate(evidence);
        selections?.Validate();
        if (catalog != null) ProductCards.Validate(catalog.Products, catalog.Entries);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ancestors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Exact(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return;
            exact.Add(path);
            for (var p = Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
                if (!ancestors.Add(p)) break;
        }
        void Root(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return;
            if (string.Equals(path, Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A whole volume cannot be a recognition scope.");
            roots.Add(path);
            Exact(path);
        }
        var copy = catalog?.Entries.SingleOrDefault(c => $"copy:{c.Id:N}" == id);
        var install = evidence?.Installations.SingleOrDefault(i => "evidence:" + i.Id == id);
        if (copy == null && install == null) throw new ArgumentException("Select a recorded installation entity.");
        if (copy != null)
        {
            Root(copy.Path);
            foreach (var folder in copy.Folders) Root(folder.Path);
        }
        // Keep competing identities and evidence, including sources outside the installation.
        foreach (var c in catalog?.Entries ?? []) Exact(Path.Combine(c.Path, c.Executable));
        foreach (var i in evidence?.Installations ?? []) Exact(i.Executable);
        if (install != null)
        {
            foreach (var c in catalog?.Entries ?? [])
                if (StringComparer.OrdinalIgnoreCase.Equals(Path.Combine(c.Path, c.Executable), install.Executable))
                {
                    Root(c.Path);
                    foreach (var folder in c.Folders) Root(folder.Path);
                }
        }
        foreach (var link in evidence?.Links ?? [])
        {
            Root(link.Path);
            Exact(link.SourcePath);
        }
        foreach (var rule in evidence?.Rules ?? [])
        {
            Exact(rule.SourcePath);
        }
        foreach (var location in selections?.Locations ?? []) Root(location.Location);
        foreach (var scope in modules.RecognitionScopes(id)) Root(scope);
        bool Retain(IndexEntry e)
        {
            if (exact.Contains(e.Path) || e.IsDirectory && ancestors.Contains(e.Path)) return true;
            for (var p = e.Path; p != null; p = Path.GetDirectoryName(p))
                if (roots.Contains(p)) return true;
            return false;
        }
        return new((_, _) => { }, Retain);
    }
}
