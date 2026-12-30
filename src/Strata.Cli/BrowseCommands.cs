using CORE.Library;

internal static class BrowseCommands
{
    internal const string Help = """
      browse [--root <collection> ...] [--catalog <json>] [--search <text>]
          [--category <text>] [--tag <text>] [--favorites] [--hidden]
          [--type <product-type>] [--status <status>] [--ambiguous] [--component <text>]
          [--artifact <kind>]
    """;

    public static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "browse") return false;
        var roots = new List<string>();
        string? catalog = null, search = null, category = null, tag = null, type = null, status = null, component = null, artifactOption = null;
        var favorites = false;
        var hidden = false;
        var ambiguous = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            if (option != "--root" && !seen.Add(option)) throw new ArgumentException($"Repeated option: {option}");
            string Value()
            {
                if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Missing value for {option}.");
                return args[i];
            }
            switch (option)
            {
                case "--root": roots.Add(Value()); break;
                case "--catalog": catalog = Value(); break;
                case "--search": search = Value(); break;
                case "--category": category = Value(); break;
                case "--tag": tag = Value(); break;
                case "--type": type = Value(); break;
                case "--status": status = Value(); break;
                case "--component": component = Value(); break;
                case "--artifact": artifactOption = Value(); break;
                case "--favorites": favorites = true; break;
                case "--hidden": hidden = true; break;
                case "--ambiguous": ambiguous = true; break;
                default: throw new ArgumentException($"Unknown option: {option}");
            }
        }
        if (roots.Count == 0 && catalog == null) throw new ArgumentException("Select a root or catalog.");
        if (type != null && !Enum.TryParse<TypeEntity>(type, true, out _))
            throw new ArgumentException("Unknown product type.");
        if (status != null && !new[] { "Installed", "FolderRunnable", "InsufficientEvidence", "Manual",
            "Changed", "Missing", "Unavailable" }.Contains(status, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Unknown status.");

        if (artifactOption != null && (!Enum.GetNames<DiscoveredArtifactKind>().Contains(artifactOption, StringComparer.OrdinalIgnoreCase) ||
            roots.Count == 0 || type != null || status != null || ambiguous || component != null ||
            category != null || tag != null || favorites || hidden))
            throw new ArgumentException("Select an artifact kind and root without product filters.");
        var discovery = roots.Count == 0 ? null : ApplicationDiscovery.Browse(roots);
        if (discovery is { IsComplete: false })
        {
            Console.Error.WriteLine("Browse is incomplete. Some paths could not be read.");
            foreach (var issue in discovery.Issues)
                Console.Error.WriteLine($"  {issue.Path}: {issue.Reason}");
            Environment.ExitCode = 1;
        }
        var entries = catalog == null ? [] : CatalogStore.Read(catalog);
        var checkedEntries = entries.Select(e => (Entry: e, Status: CatalogStore.Check(e))).ToArray();
        var catalogCounts = checkedEntries.ToLookup(e => e.Entry.Path, StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<Guid>();
        var rows = new List<Row>();
        if (discovery != null)
        {
            foreach (var item in discovery.Entries.Where(e => e.Status != DiscoveryStatus.InsufficientEvidence || e.Uncertainty != DiscoveryUncertainty.None ||
                e.LaunchCandidates.Length > 0 || e.Components.Length > 0))
            {
                var matches = checkedEntries.Where(e => !item.Ambiguous && item.Uncertainty == DiscoveryUncertainty.None &&
                    catalogCounts[item.Path].Count() == 1 &&
                    e.Status == CatalogStatus.Available &&
                    string.Equals(e.Entry.Path, item.Path, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.Combine(e.Entry.Path, e.Entry.Executable), item.MainExecutable,
                        StringComparison.OrdinalIgnoreCase)).ToArray();
                var match = matches.Length == 1 ? matches[0] : default;
                if (match.Entry != null) used.Add(match.Entry.Id);
                rows.Add(new(item.Path, item.Name, item.Type.ToString(), item.Status.ToString(),
                    item.Ambiguous, item.Uncertainty.ToString(), item.Evidence, item.Components, match.Entry,
                    item.ProductHypotheses));
            }
        }
        foreach (var (entry, state) in checkedEntries)
        {
            if (used.Contains(entry.Id)) continue;
            rows.Add(new(entry.Path, entry.DetectedName, TypeEntity.Unknow.ToString(),
                state == CatalogStatus.Available ? "Manual" : state.ToString(), false, "None",
                [$"Selected executable: {entry.Executable}"], [], entry));
        }

        // Include user names and tags in search alongside the discovery search.
        var found = search == null || discovery == null ? null :
            discovery.Search(search).Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Where(_ => artifactOption == null).OrderBy(r => r.Entry?.DisplayName ?? r.Name, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
        {
            var entry = row.Entry;
            if (!hidden && entry?.Hidden == true || favorites && entry?.Favorite != true ||
                category != null && !string.Equals(entry?.Category, category, StringComparison.OrdinalIgnoreCase) ||
                tag != null && !(entry?.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase) ?? false) ||
                type != null && !string.Equals(row.Type, type, StringComparison.OrdinalIgnoreCase) ||
                status != null && !string.Equals(row.Status, status, StringComparison.OrdinalIgnoreCase) ||
                ambiguous && !row.Ambiguous ||
                component != null && !row.Components.Any(c => Contains(c.Path, component) || Contains(c.Kind.ToString(), component)))
                continue;
            if (search != null && !(entry == null && (found?.Contains(row.Path) ?? false)) &&
                !Contains(row.Name, search) && !Contains(row.Path, search) &&
                !Contains(entry?.DisplayName, search) && !Contains(entry?.Category, search) &&
                !(entry != null && CatalogStore.AllTargets(entry).Any(t => Contains(t.Executable, search))) &&
                !(row.Hypotheses?.Any(h => Contains(h.EntryPoint, search) || h.Evidence.Any(e => Contains(e, search))) ?? false) &&
                !(entry?.Tags.Any(t => Contains(t, search)) ?? false))
                continue;
            Console.WriteLine($"{entry?.DisplayName ?? row.Name} | {row.Type} | {row.Status}" +
                (row.Ambiguous ? " | ambiguous launch target" : "") +
                (row.Uncertainty != "None" ? " | uncertainty: " + row.Uncertainty : "") + (entry?.Favorite == true ? " | favorite" : "") +
                (entry?.Hidden == true ? " | hidden" : ""));
            Console.WriteLine($"  Path: {row.Path} | Catalog ID: {entry?.Id.ToString() ?? "unregistered"}");
            if (entry != null)
                Console.WriteLine($"  Detected name: {entry.DetectedName} | Category: {entry.Category ?? "-"} | Tags: {string.Join(", ", entry.Tags)}");
            if (entry != null)
            {
                Console.WriteLine($"  Selected executable: {Path.Combine(entry.Path, entry.Executable)}");
                foreach (var target in entry.Targets) Console.WriteLine($"  Registered alternate: {target.Executable}");
                foreach (var folder in entry.Folders.Where(f => !CatalogStore.IsExcluded(entry, f.Path)))
                    Console.WriteLine($"  Linked folder: {folder.Path} | {folder.Role}");
                foreach (var folder in entry.Exclusions)
                    Console.WriteLine($"  Excluded folder: {folder}");
            }
            foreach (var evidence in row.Evidence) Console.WriteLine($"  Evidence: {evidence}");
            foreach (var hypothesis in row.Hypotheses ?? [])
                Console.WriteLine($"  Entry point hypothesis: {hypothesis.Role} | {hypothesis.EntryPoint} | {string.Join(", ", hypothesis.Evidence)}");
            foreach (var c in row.Components)
                Console.WriteLine($"  Component: {c.Kind} | {c.Path} | {string.Join(", ", c.Evidence)}");
        }
        // Package and extension evidence is reported separately from application copies.
        var artifactKind = artifactOption;
        if (discovery != null && type == null && status == null && !ambiguous &&
            component == null && category == null && tag == null && !favorites)
        {
            foreach (var artifact in discovery.Artifacts)
            {
                if (artifactKind != null && !string.Equals(artifact.Kind.ToString(), artifactKind, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (search != null && !Contains(artifact.Path, search) && !Contains(artifact.Kind.ToString(), search))
                    continue;
                Console.WriteLine($"Artifact: {artifact.Kind} | {artifact.Path}");
                foreach (var evidence in artifact.Evidence)
                    Console.WriteLine($"  Evidence: {evidence}");
            }
        }
        return true;
    }

    private static bool Contains(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false;

    private sealed record Row(string Path, string Name, string Type, string Status, bool Ambiguous, string Uncertainty,
        string[] Evidence, DiscoveryComponent[] Components, CatalogEntry? Entry, ProductHypothesis[]? Hypotheses = null);
}
