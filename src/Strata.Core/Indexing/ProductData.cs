using CORE.Plugins.Configuration;

namespace CORE.Indexing;

public sealed record ProductDataInstallation(string Id, string ProductId, string Executable,
    long SizeBytes, DateTimeOffset LastWriteUtc);
public sealed record ProductDataLink(string Path, string InstallationId, string Kind, string Source,
    DateTimeOffset ObservedUtc, string Scope, string Status, string? SourcePath = null,
    long? SourceSizeBytes = null, DateTimeOffset? SourceLastWriteUtc = null);
public sealed record ProductDataRule(string InstallationId, string Scope, string Extension, string Role,
    string Source, DateTimeOffset ObservedUtc, string? SourcePath = null,
    long? SourceSizeBytes = null, DateTimeOffset? SourceLastWriteUtc = null);
public sealed record ProductDataEvidence(ProductDataInstallation[] Installations, ProductDataLink[] Links,
    ProductDataRule[]? Rules = null);
public sealed record ProductDataRelationship(ProductDataLink Evidence, string Binding, string Assessment);
public sealed record ProductDataRole(string Role, string Source, string Reason);
public sealed record ProductDataRuleAssessment(ProductDataRule Rule, string Status);
public sealed record ProductDataContainment(string Parent, string Child, string Source, DateTimeOffset ObservedUtc,
    string Scope, string Status);
public sealed record ProductDataBinding(ProductDataInstallation Installation, string Status);
public sealed record ProductDataReport(string Path, bool Indexed, bool Stale, DateTimeOffset IndexRefreshedUtc,
    ProductDataRole[] Roles, ProductDataRelationship[] Ownership, ProductDataRelationship[] Usage,
    ProductDataRelationship[] Provenance, bool PersonalProtection, bool MixedOrUncertain,
    string[] CoverageGaps, string ActionAuthorization, ProductDataContainment? Containment,
    ProductDataBinding[] Installations, ProductDataRuleAssessment[] RuleAssessments);

/// <summary>Interpret supplied evidence against saved observations only. Never opens indexed paths.</summary>
public static class ProductData
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static bool Canonical(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && path.Length <= 4096 &&
                Path.IsPathFullyQualified(path) && Paths.Equals(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))) &&
                !path.StartsWith(@"\\", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    private static bool Within(string path, string scope) => Paths.Equals(path, scope) ||
        path.StartsWith(Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    internal static bool IsFresh(string path, IReadOnlyDictionary<string, IndexEntry> indexed, string[] gaps)
    {
        if (!indexed.TryGetValue(path, out var item) || item.Stale || gaps.Any(g => Within(path, g))) return false;
        for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
            if (indexed.TryGetValue(parent, out var ancestor) && ancestor.Stale) return false;
        return true;
    }

    internal static string Binding(ProductDataInstallation installation,
        IReadOnlyDictionary<string, IndexEntry> indexed, string[] gaps)
    {
        if (!IsFresh(installation.Executable, indexed, gaps) || indexed[installation.Executable].IsDirectory)
            return "UnavailableOrStale";
        var executable = indexed[installation.Executable];
        return executable.SizeBytes == installation.SizeBytes && executable.LastWriteUtc == installation.LastWriteUtc
            ? "MetadataMatchUnverified" : "IdentityChanged";
    }

    internal static void Validate(ProductDataEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (evidence.Installations == null || evidence.Links == null || evidence.Installations.Length > 256 ||
            evidence.Links.Length > 2048 || (evidence.Rules?.Length ?? 0) > 1024)
            throw new ArgumentException("Invalid product evidence collection.");
        static bool Text(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 256 && !s.Any(char.IsControl);
        static bool SourceValid(string? path, long? size, DateTimeOffset? written) =>
            path == null ? size == null && written == null :
            Canonical(path) && size is >= 0 && written != null && written != default(DateTimeOffset);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in evidence.Installations)
            if (i == null || !Text(i.Id) || !Text(i.ProductId) || !ids.Add(i.Id) || !Canonical(i.Executable) ||
                !i.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || i.SizeBytes < 0 || i.LastWriteUtc == default)
                throw new ArgumentException("Invalid installation identity.");
        foreach (var l in evidence.Links)
            if (l == null || !Canonical(l.Path) || !Canonical(l.Scope) || !Within(l.Path, l.Scope) ||
                !ids.Contains(l.InstallationId) || l.Kind is not ("Ownership" or "Usage" or "Provenance") ||
                !Text(l.Source) || l.ObservedUtc == default || l.Status is not ("Asserted" or "Observed" or "Conflicting") ||
                !SourceValid(l.SourcePath, l.SourceSizeBytes, l.SourceLastWriteUtc))
                throw new ArgumentException("Invalid relationship evidence.");
        foreach (var r in evidence.Rules ?? [])
            if (r == null || !ids.Contains(r.InstallationId) || !Canonical(r.Scope) || !Text(r.Source) ||
                r.ObservedUtc == default || !SourceValid(r.SourcePath, r.SourceSizeBytes, r.SourceLastWriteUtc) ||
                r.Role is not ("Save" or "Settings" or "Personal" or "Cache" or "Resources" or "ReproducibleResource") ||
                string.IsNullOrEmpty(r.Extension) || r.Extension.Length > 32 || r.Extension[0] != '.' ||
                r.Extension.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c)) || r.Extension.Length == 1)
                throw new ArgumentException("Invalid product role rule.");
    }

    public static ProductDataReport Query(string indexPath, string path, ProductDataEvidence evidence)
    {
        Validate(evidence);
        if (!Canonical(path)) throw new ArgumentException("Select an absolute canonical local path.", nameof(path));
        var paths = evidence.Installations.Select(i => i.Executable)
            .Concat(evidence.Links.Select(l => l.SourcePath).OfType<string>())
            .Concat((evidence.Rules ?? []).Select(r => r.SourcePath).OfType<string>())
            .Append(path).Distinct(Paths).ToArray();
        var snapshot = PathIndex.ReadProductDataObservations(indexPath, paths);
        return Build(path, evidence, snapshot.Entries, snapshot.RefreshedUtc, snapshot.Gaps);
    }

    /// <summary>Pure projection for fictional fixtures and callers with saved observations.</summary>
    public static ProductDataReport Build(string path, ProductDataEvidence evidence, IndexEntry[] entries,
        DateTimeOffset refreshedUtc, string[] gaps)
    {
        Validate(evidence);
        if (!Canonical(path)) throw new ArgumentException("Select an absolute canonical local path.", nameof(path));
        return Project(path, evidence, entries.ToDictionary(e => e.Path, Paths), refreshedUtc, gaps,
            PluginSettings.Current.StorageRoles, out _);
    }

    internal static ProductDataReport Project(string path, ProductDataEvidence evidence,
        IReadOnlyDictionary<string, IndexEntry> indexed, DateTimeOffset refreshedUtc, string[] gaps,
        StorageRoleSettings settings, out int pathRoleCount)
    {
        indexed.TryGetValue(path, out var item);
        bool Blocked(string p) => !IsFresh(p, indexed, gaps);
        string SourceState(string? p, long? size, DateTimeOffset? written) => p == null ? "SourceNotBound" :
            !indexed.TryGetValue(p, out var source) || source.IsDirectory || source.Stale || Blocked(p) ? "SourceUnavailableOrStale" :
            source.SizeBytes == size && source.LastWriteUtc == written ? "SourceMetadataMatchUnverified" : "SourceChanged";
        var bindings = evidence.Installations.ToDictionary(i => i.Id, i =>
        {
            return Binding(i, indexed, gaps);
        }, StringComparer.Ordinal);
        var roles = new List<ProductDataRole>();
        var rules = (evidence.Rules ?? []).Where(r => Within(path, r.Scope) &&
            Paths.Equals(Path.GetExtension(path), r.Extension)).Select(r =>
        {
            var source = SourceState(r.SourcePath, r.SourceSizeBytes, r.SourceLastWriteUtc);
            var status = item == null || item.IsDirectory || item.Stale || Blocked(path) ? "SubjectUnavailableOrStale" :
                r.ObservedUtc > refreshedUtc ? "EvidenceNewerThanIndex" :
                bindings[r.InstallationId] != "MetadataMatchUnverified" ? bindings[r.InstallationId] :
                source is not ("SourceNotBound" or "SourceMetadataMatchUnverified") ? source : "CandidateOnly";
            return new ProductDataRuleAssessment(r, status);
        }).ToArray();
        if (item != null && !item.IsDirectory)
        {
            var hint = StorageRoles.Explain(path, settings);
            roles.Add(new(hint.Role, "PathRules", hint.Reason));
            // Preserve protective evidence independently of the primary path classification.
            if (StorageRoles.IsProtected(path, Path.GetFileName(path), settings))
                roles.Add(new("Protected", "PathRules", "Potential personal or valuable content."));
            if (StorageRoles.HasCacheOrTempFolder(path, settings))
                roles.Add(new("CacheOrTemporaryContext", "PathRules", "Folder context only."));
        }
        if (roles.Count == 0) roles.Add(new("Unknown", "Index", "No indexed file role established."));
        pathRoleCount = roles.Count;
        foreach (var assessment in rules.Where(r => r.Status == "CandidateOnly"))
        {
            var r = assessment.Rule;
            roles.Add(new(r.Role, r.Source,
                $"Product rule for {r.InstallationId}; observed {r.ObservedUtc:O}; scope {r.Scope}."));
        }
        var links = evidence.Links.Where(l => Paths.Equals(l.Path, path)).Select(l =>
        {
            var binding = bindings[l.InstallationId];
            var assessment = item == null || item.Stale || Blocked(path) ? "SubjectUnavailableOrStale" :
                l.ObservedUtc > refreshedUtc ? "EvidenceNewerThanIndex" :
                l.SourcePath != null && SourceState(l.SourcePath, l.SourceSizeBytes, l.SourceLastWriteUtc) != "SourceMetadataMatchUnverified"
                    ? SourceState(l.SourcePath, l.SourceSizeBytes, l.SourceLastWriteUtc) :
                binding != "MetadataMatchUnverified" ? binding :
                l.Status == "Conflicting" ? "Conflicting" : "CandidateOnly";
            return new ProductDataRelationship(l, binding, assessment);
        }).ToArray();
        bool personal = item != null && StorageRoles.HasPersonalContext(path, item.IsDirectory, settings) ||
            roles.Any(r => r.Role is "Personal" or "Content" or "Protected" or "Save");
        bool uncertain = item == null || item.Stale || Blocked(path) || rules.Any(r => r.Status != "CandidateOnly") ||
            roles.Any(r => r.Role == "Unknown") || links.Any(l => l.Assessment != "CandidateOnly" ||
                l.Binding != "MetadataMatchUnverified") || links.Where(l => l.Evidence.Kind == "Ownership")
                .Select(l => l.Evidence.InstallationId).Distinct(StringComparer.Ordinal).Count() != 1 ||
            roles.Where(r => r.Role is "Save" or "Settings" or "Personal" or "Content" or "Cache" or "Resources" or "ReproducibleResource")
                .Select(r => r.Role).Distinct(StringComparer.Ordinal).Count() > 1 ||
            personal && roles.Any(r => r.Role is "Cache" or "CacheOrTemporaryContext" or "Resources");
        ProductDataRelationship[] Kind(string kind) => links.Where(l => l.Evidence.Kind == kind).ToArray();
        return new(path, item != null, item == null || item.Stale || Blocked(path), refreshedUtc, roles.ToArray(),
            Kind("Ownership"), Kind("Usage"), Kind("Provenance"), personal, uncertain,
            gaps.Where(g => Within(path, g) || evidence.Installations.Any(i => Within(i.Executable, g)) ||
                evidence.Links.Any(l => l.SourcePath != null && Within(l.SourcePath, g)) ||
                (evidence.Rules ?? []).Any(r => r.SourcePath != null && Within(r.SourcePath, g)))
                .Distinct(Paths).ToArray(), "None",
            item == null || Path.GetDirectoryName(path) is not { } parent ? null :
                new(parent, path, "SavedIndexPath", item.LastSeenUtc, parent,
                    item.Stale || Blocked(path) ? "Stale" : "Observed"),
            evidence.Installations.Select(i => new ProductDataBinding(i, bindings[i.Id])).ToArray(), rules);
    }
}
