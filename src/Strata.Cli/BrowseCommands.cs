using CORE.Library;

internal static class BrowseCommands
{
    internal const string Help = """
      browse [--root <collection> ...] [--catalog <json>] [--search <text>]
          [--category <text>] [--tag <text>] [--favorites] [--hidden]
          [--type <product-type>] [--status <status>] [--ambiguous] [--component <text>]
          [--artifact <kind>] [--products] [--system] [--explain [--pe]]
    """;

    public static bool Run(string[] args, TextWriter? output = null)
    {
        if (args.Length == 0 || args[0] != "browse") return false;
        var writer = output ?? Console.Out;
        var roots = new List<string>();
        string? catalog = null, search = null, category = null, tag = null, type = null, status = null, component = null, artifactOption = null;
        var favorites = false;
        var hidden = false;
        var ambiguous = false;
        var productsView = false;
        var system = false;
        var explain = false;
        var pe = false;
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
                case "--products": productsView = true; break;
                case "--system": system = true; break;
                case "--explain": explain = true; break;
                case "--pe": pe = true; break;
                default: throw new ArgumentException($"Unknown option: {option}");
            }
        }
        if (roots.Count == 0 && catalog == null) throw new ArgumentException("Select a root or catalog.");
        if (explain && (roots.Count == 0 || artifactOption != null))
            throw new ArgumentException("Use --explain with a collection root and no artifact filter.");
        if (pe && !explain) throw new ArgumentException("Use --pe with --explain.");
        if (type != null && !Enum.TryParse<TypeEntity>(type, true, out _))
            throw new ArgumentException("Unknown product type.");
        if (status != null && !new[] { "Installed", "FolderRunnable", "InsufficientEvidence", "Manual",
            "Changed", "Missing", "Unavailable" }.Contains(status, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Unknown status.");

        if (artifactOption != null && (!Enum.GetNames<DiscoveredArtifactKind>().Contains(artifactOption, StringComparer.OrdinalIgnoreCase) ||
            roots.Count == 0 || type != null || status != null || ambiguous || component != null ||
            category != null || tag != null || favorites || hidden || productsView || system))
            throw new ArgumentException("Select an artifact kind and root without product filters.");
        var discovery = roots.Count == 0 ? null : ApplicationDiscovery.Browse(roots);
        if (discovery is { IsComplete: false })
        {
            Console.Error.WriteLine("Browse is incomplete. Some paths could not be read.");
            foreach (var issue in discovery.Issues)
                Console.Error.WriteLine($"  {issue.Path}: {issue.Reason}");
            Environment.ExitCode = 1;
        }
        var catalogData = catalog == null ? new ProductCatalog([], []) : CatalogStore.ReadCatalog(catalog);
        var entries = catalogData.Entries;
        var aliasMatches = (search == null ? Array.Empty<AliasMatch>() : AppLibrary.FromCatalog(entries).SearchAliases(search))
            .ToLookup(a => a.InstallationId);
        var cards = catalogData.Products.ToDictionary(p => p.Id);
        var checkedEntries = entries.Select(e => (Entry: e, Status: CatalogStore.Check(e))).ToArray();
        var used = new HashSet<Guid>();
        var rows = new List<Row>();
        if (discovery != null)
        {
            foreach (var item in discovery.Entries.Where(e => e.Status != DiscoveryStatus.InsufficientEvidence || e.Uncertainty != DiscoveryUncertainty.None ||
                e.LaunchCandidates.Length > 0 || e.Components.Length > 0 || explain && e.ExecutableHypotheses.Length > 0))
            {
                var match = MatchCatalog(item, checkedEntries);
                if (match != null) used.Add(match.Id);
                rows.Add(new(item.Path, item.Name, item.Type.ToString(), item.Status.ToString(),
                    item.Ambiguous, item.Uncertainty.ToString(), item.Evidence, item.Components, match,
                    item.ProductHypotheses, item));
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
        ProductCard? Card(Row r) => r.Entry?.ProductId is Guid id ? cards.GetValueOrDefault(id) : null;
        Guid? lastCard = null;
        var ordered = rows.Where(_ => artifactOption == null)
            .OrderBy(r => productsView ? Card(r)?.Name ?? r.Entry?.DisplayName ?? r.Name : r.Entry?.DisplayName ?? r.Name,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => productsView ? Card(r)?.Id : null)
            .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase);
        var visible = ProductCards.Visible(entries, catalogData.Products, system).Select(e => e.Id).ToHashSet();
        foreach (var row in ordered)
        {
            var entry = row.Entry;
            if (entry != null && !visible.Contains(entry.Id) ||
                !hidden && entry?.Hidden == true || favorites && entry?.Favorite != true ||
                category != null && !string.Equals(entry?.Category, category, StringComparison.OrdinalIgnoreCase) ||
                tag != null && !(entry?.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase) ?? false) ||
                type != null && !string.Equals(row.Type, type, StringComparison.OrdinalIgnoreCase) ||
                status != null && !string.Equals(row.Status, status, StringComparison.OrdinalIgnoreCase) ||
                ambiguous && !row.Ambiguous ||
                component != null && !row.Components.Any(c => Contains(c.Path, component) || Contains(c.Kind.ToString(), component)))
                continue;
            if (search != null && !(entry == null && (found?.Contains(row.Path) ?? false)) &&
                !Contains(row.Name, search) && !Contains(row.Path, search) &&
                !Contains(Card(row)?.Name, search) &&
                !Contains(entry?.DisplayName, search) && !Contains(entry?.Category, search) &&
                !(entry != null && aliasMatches.Contains(entry.Id)) &&
                !(entry != null && CatalogStore.AllTargets(entry).Any(t => Contains(t.Executable, search))) &&
                !(row.Hypotheses?.Any(h => Contains(h.EntryPoint, search) || h.Evidence.Any(e => Contains(e, search))) ?? false) &&
                !(entry?.Tags.Any(t => Contains(t, search)) ?? false))
                continue;
            if (productsView && Card(row) is ProductCard card && lastCard != card.Id)
            {
                writer.WriteLine($"Product: {card.Name} | {card.Kind} | Product ID: {card.Id}");
                lastCard = card.Id;
            }
            writer.WriteLine($"{entry?.DisplayName ?? row.Name} | {row.Type} | {row.Status}" +
                (row.Ambiguous ? " | ambiguous launch target" : "") +
                (row.Uncertainty != "None" ? " | uncertainty: " + row.Uncertainty : "") + (entry?.Favorite == true ? " | favorite" : "") +
                (entry?.Hidden == true ? " | hidden" : ""));
            writer.WriteLine($"  Path: {row.Path} | Catalog ID: {entry?.Id.ToString() ?? "unregistered"}");
            if (entry != null)
                writer.WriteLine($"  Detected name: {entry.DetectedName} | Category: {entry.Category ?? "-"} | Tags: {string.Join(", ", entry.Tags)}");
            if (entry != null)
            {
                CatalogCommands.PrintAliasMatches(writer, aliasMatches[entry.Id]);
                writer.WriteLine($"  Selected executable: {Path.Combine(entry.Path, entry.Executable)}");
                if (productsView) writer.WriteLine($"  Version (user): {entry.UserVersion ?? "unknown"}");
                foreach (var target in entry.Targets) writer.WriteLine($"  Registered alternate: {target.Executable}");
                foreach (var folder in entry.Folders.Where(f => !CatalogStore.IsExcluded(entry, f.Path)))
                    writer.WriteLine($"  Linked folder: {folder.Path} | {folder.Role}");
                foreach (var folder in entry.Exclusions)
                    writer.WriteLine($"  Excluded folder: {folder}");
            }
            foreach (var evidence in row.Evidence) writer.WriteLine($"  Evidence: {evidence}");
            if (explain && row.Observation is { } observation)
            {
                var ranking = pe ? ExecutableMetadata.ExplainWithVersions(observation) : LaunchRanking.Explain(observation);
                PrintRanking(writer, ranking, discovery!.IsComplete);
            }
            foreach (var hypothesis in row.Hypotheses ?? [])
                writer.WriteLine($"  Entry point hypothesis: {hypothesis.Role} | {hypothesis.EntryPoint} | {string.Join(", ", hypothesis.Evidence)}");
            foreach (var c in row.Components)
                writer.WriteLine($"  Component: {c.Kind} | {c.Path} | {string.Join(", ", c.Evidence)}");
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
                writer.WriteLine($"Artifact: {artifact.Kind} | {artifact.Path}");
                foreach (var evidence in artifact.Evidence)
                    writer.WriteLine($"  Evidence: {evidence}");
            }
        }
        return true;
    }

    internal static void PrintRanking(TextWriter writer, LaunchRecommendation ranking, bool complete = true)
    {
        if (complete)
        {
            writer.WriteLine($"  Recommended target: {ranking.RecommendedTarget ?? (ranking.Tied ? "unresolved tie" : "none")} | {ranking.Reason}");
            writer.WriteLine($"  Principal process hypothesis: {ranking.PrincipalProcess ?? "none"}");
        }
        else writer.WriteLine("  Recommendation withheld due to incomplete discovery.");
        foreach (var option in ranking.Alternatives)
            writer.WriteLine($"  Rank {option.Score} | {option.Role} | {option.Context} | {option.Path} | {string.Join(" ", option.Reasons)}");
    }

    private static bool Contains(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false;

    internal static CatalogEntry? MatchCatalog(DiscoveryEntry item,
        (CatalogEntry Entry, CatalogStatus Status)[] checkedEntries)
    {
        if (item.Ambiguous || item.Uncertainty != DiscoveryUncertainty.None) return null;
        var sameFolder = checkedEntries.Where(e =>
            string.Equals(e.Entry.Path, item.Path, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (sameFolder.Length != 1 || sameFolder[0].Status != CatalogStatus.Available) return null;
        var entry = sameFolder[0].Entry;
        return string.Equals(Path.Combine(entry.Path, entry.Executable), item.MainExecutable,
            StringComparison.OrdinalIgnoreCase) ? entry : null;
    }

    private sealed record Row(string Path, string Name, string Type, string Status, bool Ambiguous, string Uncertainty,
        string[] Evidence, DiscoveryComponent[] Components, CatalogEntry? Entry, ProductHypothesis[]? Hypotheses = null,
        DiscoveryEntry? Observation = null);
}
