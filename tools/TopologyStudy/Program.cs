using System.Text.Json;

internal static partial class Program
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
    private sealed record Row(string Root, string Path, int Depth, int Exe, int Utility, int NonUtility,
        int Matched, bool Bin, bool Arch, bool Uninstaller, bool Game, bool Version, bool Guid,
        bool System, bool Maintenance, bool ParentMatch, string? Excluded);

    private static JsonElement Get(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var value) ? value : default;
    private static string? Text(JsonElement e, string key) =>
        Get(e, key).ValueKind == JsonValueKind.String ? Get(e, key).GetString() : null;
    private static int Number(JsonElement e, string key) =>
        Get(e, key).TryGetInt32(out var n) ? n : 0;
    private static bool Flag(JsonElement e, string key) => Get(e, key).ValueKind == JsonValueKind.True;
    private static void Add(string key) => Counts[key] = Counts.GetValueOrDefault(key) + 1;
    private static string SafeExclusion(string? s) => s switch
    {
        null or "" => "observed", "reparse" => "reparse", "personal" => "personal",
        "access" => "access", _ => "other"
    };
    private static string Evidence(Row r) => r.NonUtility switch
    {
        0 when r.Utility > 0 => "utility-only",
        0 when r.Exe > 0 => "unclassified-exe",
        0 when r.Matched > 0 => "inconsistent",
        0 => "no-exe",
        1 => "one-nonutility",
        _ => "multiple-nonutility"
    };
    private static string Depth(int n) => n switch { 1 => "1", 2 => "2", 3 => "3", _ => "other" };
    private static string Location(string product, string? exe)
    {
        if (exe == null) return "unresolved";
        var parent = Path.GetDirectoryName(exe);
        if (Paths.Equals(parent, product)) return "direct";
        if (parent == null) return "other";
        var relative = Path.GetRelativePath(product, parent);
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length == 1 && Paths.Equals(parts[0], "bin")) return "bin";
        if (parts.Length == 2 && Paths.Equals(parts[0], "bin") &&
            new[] { "x64", "x86", "arm64" }.Contains(parts[1], Paths)) return "bin-architecture";
        return "other";
    }
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--latest") return StudyLatest();
            if (args.Length != 2)
            {
                Console.WriteLine("Usage: TopologyStudy --latest | <report.json> <topology.jsonl>");
                return 1;
            }
            Analyze(args[0], args[1]);
            Console.WriteLine(CountsJson());
            return 0;
        }
        catch
        {
            Console.WriteLine("Study input or output could not be processed.");
            return 1;
        }
    }

    private static string CountsJson() => JsonSerializer.Serialize(Counts.OrderBy(p => p.Key)
        .ToDictionary(p => p.Key, p => p.Value), new JsonSerializerOptions { WriteIndented = true });

    private static List<Row> Analyze(string reportPath, string topologyPath)
    {
            var review = new List<Row>();
            var rows = new Dictionary<string, Row>(Paths);
            foreach (var line in File.ReadLines(topologyPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var root = Text(e, "root") ?? throw new InvalidDataException();
                var path = Text(e, "path") ?? throw new InvalidDataException();
                var row = new Row(root, path, Number(e, "depth"), Number(e, "directExe"),
                    Number(e, "utilityExe"), Number(e, "nonUtilityExe"), Number(e, "nameMatchedExe"),
                    Flag(e, "hasBin"), Flag(e, "hasArch"), Flag(e, "hasUninstaller"),
                    Flag(e, "hasGameMarker"), Flag(e, "segmentVersionLike"), Flag(e, "segmentGuidLike"),
                    Flag(e, "segmentSystemLike"), Flag(e, "segmentMaintenanceLike"),
                    Flag(e, "nameMatchesParent"), Text(e, "excludedReason"));
                if (!rows.TryAdd(path, row)) { Add("input.duplicate-path"); continue; }
                Add("rows.total");
                Add("rows.depth." + Depth(row.Depth));
                var exclusion = SafeExclusion(row.Excluded);
                Add("rows." + exclusion);
                if (exclusion != "observed") continue;
                Add("evidence." + Evidence(row));
                Add("depth-evidence." + Depth(row.Depth) + "." + Evidence(row));
                if (row.Matched > 0) Add("flags.name-matched");
                if (row.Bin) Add("flags.bin");
                if (row.Arch) Add("flags.architecture");
                if (row.Uninstaller) Add("flags.uninstaller");
                if (row.Game) Add("flags.game-marker");
                if (row.Version) Add("flags.version-like");
                if (row.Guid) Add("flags.guid-like");
                if (row.System) Add("flags.system-like");
                if (row.Maintenance) Add("flags.maintenance-like");
                if (row.ParentMatch) Add("flags.parent-name-match");
            }

            using var report = JsonDocument.Parse(File.ReadAllText(reportPath));
            var rootElement = report.RootElement;
            if (Number(rootElement, "schemaVersion") != 1) throw new InvalidDataException();
            var roots = Get(rootElement, "roots").EnumerateArray().Select(e =>
                Text(e, "path") ?? throw new InvalidDataException()).OrderByDescending(p => p.Length).ToArray();
            Add("census.loaded");
            Counts["census.roots"] = roots.Length;
            var entryPaths = new HashSet<string>(Paths);
            var productPaths = new HashSet<string>(Paths);
            foreach (var entry in Get(rootElement, "entries").EnumerateArray())
            {
                var path = Text(entry, "path") ?? throw new InvalidDataException();
                entryPaths.Add(path);
                var status = Text(entry, "status");
                if (status is not ("Installed" or "FolderRunnable")) continue;
                productPaths.Add(path);
                var exe = Text(entry, "mainExecutable");
                var root = roots.FirstOrDefault(r => Within(path, r));
                Add("products.total");
                Add("products." + status);
                if (Flag(entry, "ambiguous")) Add("products.ambiguous");
                Add("products.executable." + Location(path, exe));
                if (root == null) { Add("products.outside-roots"); continue; }
                int depth = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
                Add("products.depth." + Depth(depth));
                if (!rows.TryGetValue(path, out var row)) { Add("products.no-topology-row"); continue; }
                Add("products.depth-location." + Depth(depth) + "." + Location(path, exe));
                if (row.Version) Add("products.version-like");
                if (row.Guid) Add("products.guid-like");
                if (row.System) Add("products.system-like");
                if (row.Maintenance) Add("products.maintenance-like");
                if (row.ParentMatch) Add("products.parent-name-match");
                if (row.Game) Add("products.game-marker");
                if (row.Uninstaller) Add("products.uninstaller");
                if (row.Matched > 0) Add("products.direct-name-match");
                if (depth == 1) Add("proxy.flat-product");
                if (depth > 1) Add("proxy.nested-product");
                if (row.Version) Add("proxy.version-terminal");
                if (row.Guid) Add("proxy.guid-terminal");
                if (row.System) Add("proxy.system-terminal");
                if (row.Maintenance) Add("proxy.maintenance-terminal");
                if (row.ParentMatch) Add("proxy.repeated-parent-name");
                var parent = Path.GetDirectoryName(path);
                if (parent != null && !Paths.Equals(parent, root) && rows.TryGetValue(parent, out var pr))
                {
                    Add("products.parent." + Evidence(pr));
                    if (pr.Version) Add("proxy.version-parent");
                    if (pr.Guid) Add("proxy.guid-parent");
                    if (pr.System) Add("proxy.system-parent");
                    if (pr.Maintenance) Add("proxy.maintenance-parent");
                    if (pr.Exe == 0) Add("proxy.parent-without-exe");
                }
            }
            Counts["entries.total"] = entryPaths.Count;
            foreach (var row in rows.Values.Where(r => SafeExclusion(r.Excluded) == "observed" && r.Exe > 0))
            {
                var stage = productPaths.Contains(row.Path) ? "product" :
                    entryPaths.Contains(row.Path) ? "entry-not-product" : "no-entry";
                Add("exe-bearing." + stage);
                Add("exe-bearing." + stage + ".depth." + Depth(row.Depth));
                Add("exe-bearing." + stage + "." + Evidence(row));
                if (row.Version) Add("exe-bearing." + stage + ".version-like");
                if (row.Guid) Add("exe-bearing." + stage + ".guid-like");
                if (row.System) Add("exe-bearing." + stage + ".system-like");
                if (row.Maintenance) Add("exe-bearing." + stage + ".maintenance-like");
                if (stage == "no-entry" && row.NonUtility > 0)
                {
                    bool underProduct = false;
                    for (var parent = Path.GetDirectoryName(row.Path);
                         parent != null && !Paths.Equals(parent, row.Root);
                         parent = Path.GetDirectoryName(parent))
                        if (productPaths.Contains(parent)) { underProduct = true; break; }
                    var context = underProduct ? "under-product" : "outside-product";
                    Add("unmapped-nonutility." + context);
                    int signals = (row.Matched > 0 ? 1 : 0) + (row.Game ? 1 : 0) + (row.Uninstaller ? 1 : 0);
                    if (signals > 0 && !underProduct) review.Add(row);
                    if (signals > 0) Add("unmapped-nonutility." + context + ".any-marker");
                    if (signals >= 2) Add("unmapped-nonutility." + context + ".multiple-markers");
                    Add("unmapped-nonutility." + context + ".depth." + Depth(row.Depth));
                    if (row.Matched > 0) Add("unmapped-nonutility." + context + ".name-matched");
                    if (row.Game) Add("unmapped-nonutility." + context + ".game-marker");
                    if (row.Uninstaller) Add("unmapped-nonutility." + context + ".uninstaller");
                    if (row.Version) Add("unmapped-nonutility." + context + ".version-like");
                    if (row.System) Add("unmapped-nonutility." + context + ".system-like");
                    if (row.Maintenance) Add("unmapped-nonutility." + context + ".maintenance-like");
                }
            }
            return review;
    }

    private static bool Within(string path, string root) => Paths.Equals(path, root) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}
