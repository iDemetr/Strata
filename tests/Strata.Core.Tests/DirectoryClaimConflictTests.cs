using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DirectoryClaimConflictTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Other = Root + @"\Other";
    private const string Key = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch.AddDays(10);

    // All observations are fictional in-memory records. No paths or registry keys are opened.
    private static PathIndexDocument Index(params (string Path, bool Directory)[] entries) =>
        new(1, [Root], entries.Select(e => new IndexEntry(e.Path, e.Directory, Epoch, Epoch, false)).ToArray(), [], Epoch);

    private static UnconventionalSource Registry(string key, string name, string directory, string? version,
        DateTimeOffset? observed = null) =>
        new(UnconventionalSourceKind.Registry, Key + key,
            JsonSerializer.Serialize(new { DisplayName = name, InstallLocation = directory, DisplayVersion = version }),
            observed ?? Epoch, null);

    private static IndexedCardInstance Instance(IndexedCardReport report, string path) =>
        Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == path && i.State != "SourceClaim");

    [Fact]
    public void DifferentCurrentRegistryIdentitiesWithSameNameAndNoExecutableRemainUnresolved()
    {
        var index = Index((Folder, true));
        var sources = new[] { Registry("First", "Orbit", Folder, "1"), Registry("Second", "Orbit", Folder, "2") };
        var candidates = UnconventionalEvidence.Evaluate(index, sources, true).Candidates;
        Assert.Equal(2, candidates.Length);
        Assert.All(candidates, c => Assert.Single(c.Conflicts));
        var first = candidates.Single(c => c.SourcePath == Key + "First");
        var second = candidates.Single(c => c.SourcePath == Key + "Second");
        Assert.Contains(first.Conflicts, c => c.Contains(second.ProductId));
        Assert.Contains(second.Conflicts, c => c.Contains(first.ProductId));

        var report = IndexedCards.Build(index, sources, includeRegistry: true);
        var card = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Folder));
        var instance = card.Instances[0];
        Assert.Equal("Unresolved", card.Kind);
        Assert.Null(instance.MainExecutable);
        Assert.Empty(instance.Executables);
        Assert.Null(instance.Version);
        Assert.Contains(instance.Evidence, e => e.Source == Key + "First" && e.Detail.StartsWith("Conflict:") && e.Detail.Contains(second.ProductId));
        Assert.Contains(instance.Evidence, e => e.Source == Key + "Second" && e.Detail.StartsWith("Conflict:") && e.Detail.Contains(first.ProductId));
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "First" && v.Version == "1");
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "Second" && v.Version == "2");
    }

    [Fact]
    public void SameRegistryKeyTargetingTwoDirectoriesConflictsEvenWithoutSecondExecutable()
    {
        var index = Index((Folder, true), (Folder + @"\Orbit.exe", false), (Other, true));
        var sources = new[] { Registry("Same", "Orbit", Folder, "1"), Registry("Same", "Orbit", Other, "1") };
        var candidates = UnconventionalEvidence.Evaluate(index, sources, true).Candidates;
        Assert.Equal(2, candidates.Length);
        Assert.Contains(Assert.Single(candidates, c => c.Directory == Folder).Conflicts, c => c.Contains(Other));
        Assert.Contains(Assert.Single(candidates, c => c.Directory == Other).Conflicts, c => c.Contains(Folder));

        var report = IndexedCards.Build(index, sources, includeRegistry: true);
        Assert.Equal("Unresolved", Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Folder)).Kind);
        Assert.Contains(Instance(report, Folder).Evidence, e => e.Detail.StartsWith("Conflict:") && e.Detail.Contains(Other));
        var other = Instance(report, Other);
        Assert.Contains(other.Evidence, e => e.Detail.StartsWith("Conflict:") && e.Detail.Contains(Folder));
        Assert.Null(other.MainExecutable);
        Assert.Empty(other.Executables);
        Assert.DoesNotContain(report.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateAndInvalidatedClaimsDoNotConflictWithCurrentClaim()
    {
        var index = Index((Folder, true), (Folder + @"\Orbit.exe", false), (Other, true));
        var current = Registry("Same", "Orbit", Folder, "1");
        var old = Registry("Same", "Other", Other, "2", Epoch.AddDays(-1));
        var candidates = UnconventionalEvidence.Evaluate(index, [current, current, old], true).Candidates;
        Assert.Equal(3, candidates.Length);
        Assert.All(candidates, c => Assert.Empty(c.Conflicts));
        Assert.Equal(UnconventionalState.Invalidated, Assert.Single(candidates, c => c.Directory == Other).State);
        var report = IndexedCards.Build(index, [current, current, old], includeRegistry: true);
        Assert.DoesNotContain(Instance(report, Folder).Evidence, e => e.Detail.StartsWith("Conflict:"));
        Assert.DoesNotContain(Instance(report, Folder).SourceVersions, v => v.Version == "2");
    }

    [Fact]
    public void MatchingPackageCannotSupplyVersionWhenRegistryClaimsConflict()
    {
        var index = Index((Folder, true));
        var sources = new[] { Registry("First", "Orbit", Folder, "1"), Registry("Second", "Orbit", Folder, "2") };
        var package = new IndexedPackageRecord("pkg", "Orbit", "1", Folder, "WindowsPackageManager", Epoch, []);
        var instance = Instance(IndexedCards.Build(index, sources, packages: [package], includeRegistry: true), Folder);
        Assert.Null(instance.Version);
        Assert.Null(instance.MainExecutable);
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "First" && v.Version == "1");
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "Second" && v.Version == "2");
        Assert.Contains(instance.SourceVersions, v => v.Source == "WindowsPackageManager" && v.Version == "1");
    }

    [Fact]
    public void PackageVersionsDifferingOnlyByCaseRemainConflicting()
    {
        var index = Index((Folder, true), (Folder + @"\Orbit.exe", false));
        var first = new IndexedPackageRecord("pkg", "Orbit", "1A", Folder, "WindowsPackageManager", Epoch, []);
        var second = first with { Version = "1a" };
        var report = IndexedCards.Build(index, packages: [first, second]);
        var card = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Folder && i.State != "SourceClaim"));
        var instance = card.Instances[0];
        Assert.Equal("Unresolved", card.Kind);
        Assert.Null(instance.Version);
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflicting package", StringComparison.Ordinal));
        Assert.Contains(instance.SourceVersions, v => v.Source == first.Source && v.ProductId == "pkg" && v.Version == "1A");
        Assert.Contains(instance.SourceVersions, v => v.Source == first.Source && v.ProductId == "pkg" && v.Version == "1a");
    }

    [Fact]
    public void VerifiedCopyRetainsUserChoicesDespiteConflictingRegistryClaims()
    {
        var exe = Folder + @"\Orbit.exe";
        var index = Index((Folder, true), (exe, false));
        var hash = new string('A', 64);
        var copy = new CatalogEntry(Guid.NewGuid(), Folder, "Orbit.exe", hash, "My Orbit", null, null, [], true, false)
            { UserVersion = "user-edited" };
        var sources = new[] { Registry("First", "Orbit", Folder, "1"), Registry("Second", "Orbit", Folder, "2") };
        var report = IndexedCards.Build(index, sources, new ProductCatalog([], [copy]), includeRegistry: true,
            identityProofs: [new(exe, hash, Epoch)]);
        var card = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy");
        var instance = card.Instances[0];
        Assert.Equal(copy.Id, instance.CatalogId);
        Assert.Equal("user-edited", instance.Version);
        Assert.Contains(instance.Evidence, e => e.Detail.StartsWith("Conflict:"));
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "First" && v.Version == "1");
        Assert.Contains(instance.SourceVersions, v => v.Source == Key + "Second" && v.Version == "2");
    }
}
