using System.Security;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CORE.Indexing;
using CORE.Plugins.Library;
using CORE.Library;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace CORE.Plugins.Sources;

public sealed record InventoryIssue(string Source, string Reason);
/// <summary>Portable, normalized observations. Manifest bodies and credentials are never stored.</summary>
public sealed record InventoryObservation(DateTimeOffset IndexUtc, UnconventionalSource[] Sources,
    IndexedPackageRecord[] Packages, InventoryIssue[] Issues, string? IndexRevision = null);

public interface IInventoryNativeSource
{
    UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues);
    IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues);
    UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Registry(epoch, issues);
    }
    IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Packages(epoch, issues);
    }
}

public static class InventorySources
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    internal const int MaxTotalManifestChars = 16 * 1024 * 1024;
    /// <summary>Refresh explicitly selected roots, collecting metadata only during this traversal.
    /// Null roots selects all verified volumes. Registry and packages require separate opt-ins.</summary>
    public static (PathIndexDocument Index, InventoryObservation Observation) Refresh(string database,
        IEnumerable<string>? roots, bool registry = false, bool packages = false,
        Action<PathIndexProgress>? report = null, CancellationToken cancellationToken = default, bool saveObservations = false)
    {
        var result = RefreshVerified(database, roots, registry, packages, null, report: report, cancellationToken: cancellationToken, saveObservations: saveObservations);
        return (result.Index, result.Observation);
    }

    internal static (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs)
        RefreshVerified(string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog? catalog,
            Func<IVolumeTopologySource>? topology = null, Func<string, string, bool>? matches = null,
            Action<PathIndexProgress>? report = null, CancellationToken cancellationToken = default, bool saveObservations = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        InventoryObservation? observation = null;
        IndexedIdentityProof[] proofs = [];
        var volumes = catalog == null ? null : (topology?.Invoke() ?? new WindowsVolumeTopologySource()).Enumerate(DateTimeOffset.UtcNow);
        bool SameVolume(string path)
        {
            if (volumes == null) return false;
            var mount = volumes.Volumes.Where(v => v.Available)
                .SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
                .Where(x => StringComparer.OrdinalIgnoreCase.Equals(Path.TrimEndingDirectorySeparator(path),
                    Path.TrimEndingDirectorySeparator(x.Mount)) ||
                    path.StartsWith(Path.EndsInDirectorySeparator(x.Mount) ? x.Mount :
                        x.Mount + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Mount.Length).FirstOrDefault();
            return mount.Volume != null && (matches ?? WindowsVolumeTopologySource.Matches)(mount.Mount, mount.Volume.Identity);
        }
        var index = PathIndex.RefreshInventory(database, roots, (fresh, verified, revision) =>
        {
            observation = Collect(fresh, e => PathIndex.ReadFreshManifest(e, verified,
                UnconventionalEvidence.MaxContentChars), new WindowsInventoryNativeSource(), registry, packages, cancellationToken) with { IndexRevision = revision };
            if (catalog != null)
                proofs = PathIndex.VerifyCatalog(fresh, catalog, p => verified(p) && SameVolume(p), cancellationToken,
                    matches ?? WindowsVolumeTopologySource.Matches);
            return saveObservations ? InventorySnapshot.Encode(observation) : null;
        }, report, cancellationToken);
        return (index, observation!, proofs);
    }

    // The injected reader is used only with fresh, unblocked index entries.
    internal static InventoryObservation Collect(PathIndexDocument index, Func<IndexEntry, string> read,
        IInventoryNativeSource native, bool registry, bool packages, CancellationToken cancellationToken = default)
    {
        var issues = new List<InventoryIssue>();
        foreach (var entry in index.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!entry.Stale && entry.Metadata?.Issue != null)
                issues.Add(new(entry.Path, entry.Metadata.Issue));
        }
        var transient = new List<UnconventionalSource>();
        int totalChars = 0;
        var blocked = index.Issues.Select(i => i.Path)
            .Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (blocked.Contains(p)) return true;
            return false;
        }
        foreach (var e in index.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (e.IsDirectory || e.Stale || e.LastSeenUtc != index.RefreshedUtc) continue;
            var name = Path.GetFileName(e.Path);
            UnconventionalSourceKind kind;
            if (Paths.Equals(name, "AppxManifest.xml")) kind = UnconventionalSourceKind.ApplicationManifest;
            else if (name.StartsWith("appmanifest_", StringComparison.OrdinalIgnoreCase) &&
                     name.EndsWith(".acf", StringComparison.OrdinalIgnoreCase) &&
                     Paths.Equals(Path.GetFileName(Path.GetDirectoryName(e.Path)), "steamapps"))
                kind = UnconventionalSourceKind.SteamManifest;
            else continue;
            if (Blocked(e.Path)) continue;
            if (transient.Count >= UnconventionalEvidence.MaxSources)
            { issues.Add(new("Manifests", "SourceLimit")); break; }
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = read(e);
                if (content.Length > UnconventionalEvidence.MaxContentChars) throw new IOException();
                if (content.Length > MaxTotalManifestChars - totalChars)
                { issues.Add(new("Manifests", "ContentLimit")); break; }
                totalChars += content.Length;
                transient.Add(new(kind, e.Path, content, index.RefreshedUtc, e.LastWriteUtc));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { issues.Add(new(e.Path, "ManifestUnavailableOrChanged")); }
        }
        // Normalize to the minimal fields consumed by the offline evaluator.
        cancellationToken.ThrowIfCancellationRequested();
        var evaluation = transient.Count == 0 ? new UnconventionalReport(index.Roots, index.Issues, [], [], []) :
            UnconventionalEvidence.Evaluate(index, transient, includeRegistry: false,
                indexedEntries: null, includeExecutableObservations: false);
        issues.AddRange(evaluation.Rejected.Select(r => new InventoryIssue("Manifests", r)));
        var normalized = new List<UnconventionalSource>();
        var byPath = transient.ToDictionary(s => s.SourcePath, Paths);
        foreach (var candidate in evaluation.Candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = byPath[candidate.SourcePath];
            string content;
            if (source.Kind == UnconventionalSourceKind.ApplicationManifest)
            {
                using var reader = XmlReader.Create(new StringReader(source.Content), new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = UnconventionalEvidence.MaxContentChars });
                var identity = XDocument.Load(reader).Root!.Elements().Single(e => e.Name.LocalName == "Identity");
                content = new XElement("Package", new XElement("Identity",
                    new XAttribute("Name", (string)identity.Attribute("Name")!),
                    candidate.Version is { } version ? new XAttribute("Version", version) : null,
                    identity.Attribute("Publisher") is { } publisher ? new XAttribute("Publisher", publisher.Value) : null)).ToString();
            }
            else
            {
                static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                content = "\"AppState\" { \"appid\" " + Quote(candidate.ProductId["steam:".Length..]) +
                    " \"name\" " + Quote(candidate.Name) + " \"installdir\" " +
                    Quote(Path.GetFileName(candidate.RecordedDirectory ?? candidate.Directory)) + " }";
            }
            normalized.Add(source with { Content = content });
        }
        if (registry)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var records = native.Registry(index.RefreshedUtc, issues, cancellationToken);
            if (normalized.Count + records.Length > UnconventionalEvidence.MaxSources)
                issues.Add(new("Registry", "SourceLimit"));
            normalized.AddRange(records.Take(UnconventionalEvidence.MaxSources - normalized.Count));
        }
        cancellationToken.ThrowIfCancellationRequested();
        var packageRecords = packages ? native.Packages(index.RefreshedUtc, issues, cancellationToken) : [];
        return new(index.RefreshedUtc, normalized.ToArray(), packageRecords, issues.ToArray());
    }
}

internal sealed class WindowsInventoryNativeSource : IInventoryNativeSource
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    public UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues) => Registry(epoch, issues, default);
    public UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues, CancellationToken cancellationToken)
    {
        var result = new List<UnconventionalSource>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(Uninstall, writable: false);
                if (uninstall == null) continue;
                foreach (var key in uninstall.GetSubKeyNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (result.Count >= UnconventionalEvidence.MaxSources)
                    { issues.Add(new("Registry", "SourceLimit")); return result.ToArray(); }
                    try
                    {
                        using var item = uninstall.OpenSubKey(key, writable: false);
                        if (item == null) continue;
                        const RegistryValueOptions noExpand = RegistryValueOptions.DoNotExpandEnvironmentNames;
                        var name = item.GetValue("DisplayName", null, noExpand) as string;
                        var location = item.GetValue("InstallLocation", null, noExpand) as string;
                        var version = UnconventionalEvidence.VersionEvidence(item.GetValue("DisplayVersion", null, noExpand) as string);
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(location)) continue;
                        var prefix = hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
                        // Registry views may expose the same key. Keep distinct observations in memory
                        // without inventing a filesystem path or modifying the registry key name.
                        result.Add(new(UnconventionalSourceKind.Registry, prefix + "\\" + Uninstall + "\\" + key,
                            JsonSerializer.Serialize(new { DisplayName = name, InstallLocation = location, DisplayVersion = version }),
                            epoch, null));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                    { issues.Add(new("Registry", "RecordUnavailable")); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            { issues.Add(new("Registry", hive + "/" + view + ":Unavailable")); }
        }
        return result.Distinct().ToArray();
    }

    public IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues) => Packages(epoch, issues, default);
    public IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var records = new List<IndexedPackageRecord>();
        try
        {
            var manager = new PackageManager();
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var p in manager.FindPackagesForUser(""))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (records.Count >= UnconventionalEvidence.MaxSources)
                { issues.Add(new("WindowsPackageManager", "SourceLimit")); break; }
                try
                {
                    records.Add(new(p.Id.FullName, p.Id.Name,
                        $"{p.Id.Version.Major}.{p.Id.Version.Minor}.{p.Id.Version.Build}.{p.Id.Version.Revision}",
                        p.InstalledLocation?.Path, "WindowsPackageManager", epoch, ["Current-user package registration"]));
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
                { issues.Add(new("WindowsPackageManager", "RecordUnavailable")); }
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        { issues.Add(new("WindowsPackageManager", "Unavailable")); }
        return records.ToArray();
    }
}
