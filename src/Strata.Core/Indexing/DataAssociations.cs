using System.Security.Cryptography;
using System.Text;
using CORE.Entities;
using CORE.History;
using CORE.Library;
using CORE.Plugins.Configuration;

namespace CORE.Indexing;

public sealed record IndexedDataAssociation(string Path, string InstallationId, string Kind, string Source,
    string Status, string Reason, DateTimeOffset ObservedUtc = default, string? Name = null);
public sealed record DataAssociationResult(IndexedDataAssociation[] Associations, ProductDataEvidence Evidence);

/// <summary>Correlate saved observations without opening indexed paths. All inferred links require review.</summary>
public static class DataAssociations
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static string Key(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    private static string Id(string path, long size, DateTimeOffset written) => "auto-" + Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(path.ToUpperInvariant() + "|" + size.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + written.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture))))[..24];
    internal static bool IsDataRole(string path, StorageRoleSettings? rules = null)
    {
        rules ??= PluginSettings.Current.StorageRoles;
        var hint = StorageRoles.Explain(path, rules).Role;
        return DataRoleContext.Roles(path, "File", [hint], false, rules)
            .Any(r => r is "Save" or "Settings" or "Cache" or "Log" or "Resources" or "Modification" or "Diagnostics");
    }
    internal static IEnumerable<(string Path, string Product, string? Company)> ContextScopes(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (int n = 0; n < parts.Length; n++)
        {
            bool app = Paths.Equals(parts[n], "AppData") && n + 2 < parts.Length &&
                (Paths.Equals(parts[n + 1], "Local") || Paths.Equals(parts[n + 1], "Roaming") || Paths.Equals(parts[n + 1], "LocalLow"));
            bool docs = Paths.Equals(parts[n], "Documents") || Paths.Equals(parts[n], "Saved Games");
            if (!app && !docs) continue;
            int pos = n + (app ? 2 : 1);
            if (docs && pos < parts.Length && Paths.Equals(parts[pos], "My Games")) pos++;
            if (pos >= parts.Length - 1) continue;
            yield return (string.Join(Path.DirectorySeparatorChar, parts.Take(pos + 1)), parts[pos], null);
            if (pos + 1 < parts.Length - 1)
                yield return (string.Join(Path.DirectorySeparatorChar, parts.Take(pos + 2)), parts[pos + 1], parts[pos]);
        }
    }
    public static DataAssociationResult Build(PathIndexDocument index, ProductCatalog? catalog = null,
        ProductDataEvidence? evidence = null, UserSelections? selections = null,
        InstallationPassport[]? passports = null, StorageRoleSettings? roles = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (evidence != null) ProductData.Validate(evidence);
        var supplied = evidence ?? new ProductDataEvidence([], []);
        var installs = supplied.Installations;
        var links = (evidence?.Links ?? []).ToList();
        var associations = new List<IndexedDataAssociation>();
        var candidates = new List<(ProductDataInstallation Install, string GraphId, string Product, string? Company, string Dir)>();
        var entries = index.Entries.ToDictionary(e => e.Path, Paths);
        var gaps = index.Issues.Select(i => i.Path).Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToArray();
        var bindings = installs.ToDictionary(i => i.Id, i => ProductData.Binding(i, entries, gaps), StringComparer.Ordinal);
        var used = installs.Select(i => i.Executable).ToHashSet(Paths);
        foreach (var i in installs)
            candidates.Add((i, "evidence:" + i.Id, i.ProductId,
                (entries.GetValueOrDefault(i.Executable)?.Metadata?.Pe?.Company), Path.GetDirectoryName(i.Executable)!));
        foreach (var c in catalog?.Entries ?? [])
        {
            if (Path.GetDirectoryName(c.Path) == null) continue;
            var exe = Path.Combine(c.Path, c.Executable);
            if (!used.Contains(exe) && entries.TryGetValue(exe, out var item) &&
                item.SizeBytes is { } size && item.LastWriteUtc is { } written)
            {
                var i = new ProductDataInstallation("copy-" + c.Id.ToString("N"), c.DetectedName, exe, size, written);
                candidates.Add((i, "copy:" + c.Id.ToString("N"), c.DetectedName, item.Metadata?.Pe?.Company, c.Path));
            }
            var copyStatus = ProductData.IsFresh(exe, entries, gaps) ? "CatalogRecordedUnverified" : "UnavailableOrStale";
            if (Path.GetDirectoryName(c.Path) != null)
                associations.Add(new(c.Path, "copy:" + c.Id.ToString("N"), "Containment", "Catalog", copyStatus,
                    "Recorded installation scope; identity unverified.", index.RefreshedUtc, c.DetectedName));
            var matching = supplied.Installations.Where(i => Paths.Equals(i.Executable, exe)).ToArray();
            if (matching.Length == 1 && bindings[matching[0].Id] == "MetadataMatchUnverified" &&
                (catalog?.Entries.Count(x => Paths.Equals(Path.Combine(x.Path, x.Executable), exe)) ?? 0) == 1)
                candidates.Add((matching[0], "copy:" + c.Id.ToString("N"), c.DetectedName,
                    entries.GetValueOrDefault(exe)?.Metadata?.Pe?.Company, c.Path));
            foreach (var folder in c.Folders.Where(f => Path.GetDirectoryName(f.Path) != null && !CatalogStore.IsExcluded(c.Exclusions, f.Path)))
                associations.Add(new(folder.Path, "copy:" + c.Id.ToString("N"), "Usage", "Catalog",
                    "Asserted", "Recorded folder association; identity unverified.", index.RefreshedUtc, c.DetectedName));
        }
        foreach (var c in catalog?.Entries ?? []) used.Add(Path.Combine(c.Path, c.Executable));
        foreach (var e in index.Entries)
        {
            if (e.IsDirectory || !e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || used.Contains(e.Path) ||
                e.SizeBytes is not { } size || e.LastWriteUtc is not { } written) continue;
            var pe = e.Metadata?.Pe;
            var dir = Path.GetDirectoryName(e.Path);
            var stem = Key(Path.GetFileNameWithoutExtension(e.Path));
            if (dir == null || stem.Length < 3) continue;
            var product = pe?.Product;
            bool metadata = product != null && (Key(product) == stem || Key(product) == Key(Path.GetFileName(dir))) && !string.IsNullOrWhiteSpace(pe?.Company);
            bool layout = Key(Path.GetFileName(dir)) == stem;
            if ((!metadata && !layout) || Path.GetDirectoryName(dir) == null) continue;
            var i = new ProductDataInstallation(Id(e.Path, size, written), product ?? Path.GetFileNameWithoutExtension(e.Path),
                e.Path, size, written);
            candidates.Add((i, "evidence:" + i.Id, i.ProductId, pe?.Company, dir));
        }
        foreach (var c in candidates.Where(c => Path.GetDirectoryName(c.Dir) != null))
            associations.Add(new(c.Dir, c.GraphId, "Containment", "ExecutablePath",
                (bindings.TryGetValue(c.Install.Id, out var binding) && binding != "MetadataMatchUnverified") ||
                    !ProductData.IsFresh(c.Install.Executable, entries, gaps) ? "UnavailableOrStale" : "CandidateOnly",
                "Executable location indicates containment only: " + c.Install.Executable, index.RefreshedUtc, c.Product));
        // Match contextual roots only when a recognized file role corroborates the layout.
        var byName = candidates.ToLookup(c => Key(c.Product), StringComparer.Ordinal);
        foreach (var entry in index.Entries)
        {
            if (entry.IsDirectory || !IsDataRole(entry.Path, roles)) continue;
            foreach (var root in ContextScopes(entry.Path))
            foreach (var c in byName[Key(root.Product)])
            {
                if (root.Company != null && (string.IsNullOrEmpty(c.Company) || Key(c.Company) != Key(root.Company))) continue;
                var status = !ProductData.IsFresh(entry.Path, entries, gaps) ||
                    !ProductData.IsFresh(c.Install.Executable, entries, gaps) ||
                    bindings.TryGetValue(c.Install.Id, out var binding) && binding != "MetadataMatchUnverified"
                    ? "StaleCandidate" : "CandidateOnly";
                associations.Add(new(root.Path, c.GraphId, "Usage", "IndexedLayout", status,
                    "Candidate executable: " + c.Install.Executable + "; contextual layout and product evidence require review.",
                    entry.LastSeenUtc, c.Product));
            }
        }
        foreach (var l in links)
        {
            var report = ProductData.Project(l.Path, supplied, entries, index.RefreshedUtc, gaps,
                roles ?? PluginSettings.Current.StorageRoles, out _);
            var assessed = report.Ownership.Concat(report.Usage).Concat(report.Provenance)
                .First(r => r.Evidence == l);
            associations.Add(new(l.Path, "evidence:" + l.InstallationId, l.Kind, l.Source, assessed.Assessment,
                "Supplied status: " + l.Status + "; binding: " + assessed.Binding + "; source: " + l.SourcePath,
                l.ObservedUtc, l.InstallationId));
        }
        foreach (var set in selections?.Sets ?? [])
            foreach (var member in selections!.Locations.Where(l => set.Members.Contains(l.Id) && l.Kind is "File" or "Directory"))
                foreach (var copy in set.CatalogCopies)
                    associations.Add(new(member.Location, "copy:" + copy.ToString("N"), "Usage", "UserSelection", "Asserted",
                        "Explicit user association; action requires separate authorization.", set.EditedUtc, set.Label));
        foreach (var p in passports ?? [])
            foreach (var o in p.Observations)
            {
                if (Path.GetDirectoryName(o.Path) != null)
                    associations.Add(new(o.Path, "passport:" + p.Id.ToString("N"), "Containment", "Passport", "Historical",
                    "Recorded historical installation scope; current identity unverified.", o.ObservedUtc, p.Name));
                foreach (var f in o.Folders.Where(f => Path.GetDirectoryName(f.Path) != null && !CatalogStore.IsExcluded(o.Exclusions, f.Path)))
                    associations.Add(new(f.Path, "passport:" + p.Id.ToString("N"), "Usage", "Passport",
                        "Historical", "Recorded historical folder; current identity unverified.", o.ObservedUtc, p.Name));
            }
        return new(associations.Distinct().ToArray(), supplied);
    }
}
