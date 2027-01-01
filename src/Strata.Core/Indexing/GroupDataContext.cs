using CORE.Modules;
using CORE.Plugins.Configuration;

namespace CORE.Indexing;

/// <summary>Compact counts for contextual roots, collected from the saved index only.</summary>
internal sealed class GroupDataContext(StorageRoleSettings rules)
{
    private enum Area { Fixture, Bundle, Modification }
    private sealed class Counts
    {
        public long Files, Documentation, Code, Media, Other, Saves, DirectNotes;

        public Counts Plus(Counts b) => new() { Files = Files + b.Files, Documentation = Documentation + b.Documentation,
            Code = Code + b.Code, Media = Media + b.Media, Other = Other + b.Other, Saves = Saves + b.Saves,
            DirectNotes = DirectNotes + b.DirectNotes };
    }

    private readonly Dictionary<(string Path, Area Area, bool Historical), Counts> roots = new();
    private string? lastDirectory;
    private (string Path, Area Area)[] lastAreas = [];
    public static readonly DataValueContext Empty = new(false, false, false, []);
    private static readonly HashSet<string> Docs = new(StringComparer.OrdinalIgnoreCase) { ".md", ".txt", ".rst", ".pdf", ".html" };
    private static readonly HashSet<string> Code = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".py", ".js", ".ts", ".lua", ".ps1", ".sh", ".cpp", ".h", ".java" };

    private static bool PackageDocumentation(string path)
    {
        if (!Docs.Contains(Path.GetExtension(path))) return false;
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Equals("readme", StringComparison.OrdinalIgnoreCase) || name.Equals("license", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("changelog", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "docs", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "documentation", StringComparison.OrdinalIgnoreCase);
    }

    private bool PersonalWithinModification(string path, bool directory)
    {
        for (string? p = directory ? path : Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
        {
            var name = Path.GetFileName(p);
            if (Classify(name) == Area.Modification) return false;
            if (rules.PersonalFolders.Contains(name) || rules.SaveFolders.Contains(name)) return true;
        }
        return false;
    }

    private static Area? Classify(string name)
    {
        if (name.Equals("tests", StringComparison.OrdinalIgnoreCase) || name.Equals("test", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("fixtures", StringComparison.OrdinalIgnoreCase) || name.Equals("testdata", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("__tests__", StringComparison.OrdinalIgnoreCase)) return Area.Fixture;
        bool bundle = name.Equals("dependencies", StringComparison.OrdinalIgnoreCase) || name.Equals("vendor", StringComparison.OrdinalIgnoreCase);
        if (!bundle && name.IndexOfAny(['_', '-', ' ']) >= 0)
            bundle = name.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries).Any(t =>
                t.Equals("dependencies", StringComparison.OrdinalIgnoreCase) || t.Equals("vendor", StringComparison.OrdinalIgnoreCase));
        if (bundle || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("third_party", StringComparison.OrdinalIgnoreCase) || name.Equals(".venv", StringComparison.OrdinalIgnoreCase)) return Area.Bundle;
        if (name.EndsWith("mods", StringComparison.OrdinalIgnoreCase) || name.Equals("modifications", StringComparison.OrdinalIgnoreCase))
            return Area.Modification;
        return null;
    }

    private static IEnumerable<(string Path, Area Area)> Areas(string start)
    {
        for (string? p = start; p != null; p = Path.GetDirectoryName(p))
        {
            var area = Classify(Path.GetFileName(p));
            if (area == null) continue;
            if (area != Area.Modification) yield return (p, area.Value);
            else
            {
                // Examine each package directory below the container independently.
                for (string? package = start; package != null && !string.Equals(package, p, StringComparison.OrdinalIgnoreCase);
                     package = Path.GetDirectoryName(package)) yield return (package, area.Value);
                if (string.Equals(start, p, StringComparison.OrdinalIgnoreCase)) yield return (p, area.Value);
            }
        }
    }

    private (string Path, Area Area)[] AreasFor(string path, bool directory)
    {
        var current = directory ? path : Path.GetDirectoryName(path);
        if (string.Equals(current, lastDirectory, StringComparison.Ordinal)) return lastAreas;
        lastDirectory = current;
        lastAreas = current == null ? [] : Areas(current).ToArray();
        return lastAreas;
    }

    public bool IsRelevant(string path) => AreasFor(path, directory: false).Length != 0;

    public void Observe(string path, bool historical)
    {
        var extension = Path.GetExtension(path);
        foreach (var root in AreasFor(path, directory: false))
        {
            var key = (root.Path.ToUpperInvariant(), root.Area, historical);
            if (!roots.TryGetValue(key, out var counts)) roots.Add(key, counts = new());
            counts.Files++;
            if (Docs.Contains(extension)) counts.Documentation++;
            else if (Code.Contains(extension)) counts.Code++;
            else if (rules.ResourceMedia.Contains(extension)) counts.Media++;
            else counts.Other++;
            if (rules.SaveExtensions.Contains(extension)) counts.Saves++;
            if (string.Equals(Path.GetDirectoryName(path), root.Path, StringComparison.OrdinalIgnoreCase) &&
                (Docs.Contains(extension) || Code.Contains(extension))) counts.DirectNotes++;
        }
    }

    public DataValueContext Explain(string path, bool executable = false, bool directory = false, bool historical = false)
    {
        var areas = AreasFor(path, directory);
        if (areas.Length == 0) return Empty;
        bool fixture = false, bundled = false, modification = false;
        var sources = new List<string>();
        foreach (var root in areas)
        {
            if (root.Area == Area.Modification && PersonalWithinModification(path, directory)) continue;
            roots.TryGetValue((root.Path.ToUpperInvariant(), root.Area, false), out var fresh);
            Counts? past = null;
            if (historical) roots.TryGetValue((root.Path.ToUpperInvariant(), root.Area, true), out past);
            var counts = fresh == null ? past : past == null ? fresh : fresh.Plus(past);
            if (counts == null) continue;
            // Explicit personal and history locations remain reviewable even inside a package or test tree.
            var relative = Path.GetRelativePath(root.Path, path).Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            bool personal = relative.Take(directory ? relative.Length : Math.Max(0, relative.Length - 1)).Any(s => rules.PersonalFolders.Contains(s) ||
                rules.SaveFolders.Contains(s) || s.Equals(".git", StringComparison.OrdinalIgnoreCase));
            if (personal || path.Split(['\\', '/']).Contains(".git", StringComparer.OrdinalIgnoreCase)) continue;
            bool fixtureStructure = Path.GetFileName(root.Path).Equals("fixtures", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(root.Path).Equals("testdata", StringComparison.OrdinalIgnoreCase) ||
                relative.Take(directory ? relative.Length : Math.Max(0, relative.Length - 1)).Any(s => s.Equals("data", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("fixtures", StringComparison.OrdinalIgnoreCase) || s.Equals("testdata", StringComparison.OrdinalIgnoreCase));
            bool matches = root.Area switch
            {
                Area.Fixture => counts.Code > 0 && counts.Files >= 2 || fixtureStructure && counts.Files >= 2 &&
                    (counts.Saves > 0 || counts.Documentation > 0),
                Area.Bundle => counts.Code > 0 && (counts.Documentation > 0 || counts.Media > 0 || counts.Other > 0) ||
                    counts.Media >= 2,
                Area.Modification => !executable && counts.DirectNotes > 0 && counts.Other > 0,
                _ => false
            };
            if (!matches) continue;
            fixture |= root.Area == Area.Fixture;
            bundled |= root.Area == Area.Bundle;
            modification |= root.Area == Area.Modification;
            sources.Add($"GroupContext: {root.Area} structure at {root.Path} ({counts.Files} files; {counts.Documentation} documents, {counts.Code} scripts or source, {counts.Media} media). Purpose remains unverified.");
        }
        if (sources.Count == 0) return Empty;
        return new(fixture, bundled, modification, [.. sources])
            { ModificationDocumentation = modification && !directory && PackageDocumentation(path) };
    }
}
