using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PackageManifestConflictTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Exe = Folder + @"\Orbit.exe";
    private const string Manifest = Folder + @"\AppxManifest.xml";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    private static PathIndexDocument Index() => new(1, [Root],
        [new(Folder, true, Epoch, Epoch, false), new(Exe, false, Epoch, Epoch, false),
            new(Manifest, false, Epoch, Epoch, false)], [], Epoch);

    private static UnconventionalSource ManifestSource() => new(UnconventionalSourceKind.ApplicationManifest,
        Manifest, """<Package><Identity Name="Orbit" Version="1.0" /></Package>""", Epoch, Epoch);

    private static IndexedPackageRecord Package(string name = "Orbit", string version = "1.0",
        DateTimeOffset? observed = null) =>
        new("fiction", name, version, Folder, "WindowsPackageManager", observed ?? Epoch, []);

    [Theory]
    [InlineData("Other", "1.0")]
    [InlineData("Orbit", "2.0")]
    public void ContradictionKeepsBothVersionsAndPreventsAutomaticGrouping(string name, string version)
    {
        var report = IndexedCards.Build(Index(), [ManifestSource()], packages: [Package(name, version)]);
        Assert.DoesNotContain(report.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
        var instance = Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == Folder && i.State != "SourceClaim");
        Assert.Null(instance.Version);
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflict:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(instance.SourceVersions, v => v.Source == Manifest && v.Version == "1.0");
        Assert.Contains(instance.SourceVersions, v => v.Source == "WindowsPackageManager" && v.Version == version);
    }

    [Fact]
    public void MatchingAndStalePackageRecordsDoNotBlockGrouping()
    {
        var report = IndexedCards.Build(Index(), [ManifestSource()],
            packages: [Package(), Package("Other", "2.0", Epoch.AddDays(-1))]);
        var card = Assert.Single(report.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
        Assert.Equal("1.0", card.Instances[0].Version);
        Assert.DoesNotContain(card.Instances[0].Evidence, e => e.Detail.Contains("Conflict:"));
    }

    [Fact]
    public void VerifiedCatalogPreservesUserVersionAndConflictingSourceVersions()
    {
        var hash = new string('A', 64);
        var copy = new CatalogEntry(Guid.NewGuid(), Folder, "Orbit.exe", hash, "Orbit", null, null, [], false, false)
            { UserVersion = "user-edited" };
        var report = IndexedCards.Build(Index(), [ManifestSource()], new ProductCatalog([], [copy]),
            packages: [Package(version: "2.0")], identityProofs: [new(Exe, hash, Epoch)]);
        var instance = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Equal("user-edited", instance.Version);
        Assert.Contains(instance.SourceVersions, v => v.Source == Manifest && v.Version == "1.0");
        Assert.Contains(instance.SourceVersions, v => v.Source == "WindowsPackageManager" && v.Version == "2.0");
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflict:"));
    }

    [Fact]
    public void DirectoryOnlyClaimsBoundConflictMessagesAndKeepVersions()
    {
        var index = Index() with { Entries = [new(Folder, true, Epoch, Epoch, false),
            new(Manifest, false, Epoch, Epoch, false)] };
        var packages = Enumerable.Range(0, 20).Select(i => Package(version: "2." + i) with
            { Identity = "fiction-" + i }).ToArray();
        var report = IndexedCards.Build(index, [ManifestSource()], packages: packages);
        var instance = Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == Folder && i.State != "SourceClaim");
        Assert.Equal("Unresolved", instance.State);
        Assert.Null(instance.MainExecutable);
        Assert.Empty(instance.Executables);
        Assert.Null(instance.Version);
        Assert.Equal(21, instance.SourceVersions.Length);
        var conflicts = instance.Evidence.Where(e => e.Detail.StartsWith("Conflict:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(9, conflicts.Length);
        Assert.Contains(conflicts, e => e.Detail.Contains("omitted", StringComparison.Ordinal));
    }

    [Fact]
    public void StaleManifestAndOtherPackageNamespacesCannotConflictWithWindowsRegistration()
    {
        var stale = ManifestSource() with { ObservedUtc = Epoch.AddDays(-1) };
        var staleReport = IndexedCards.Build(Index(), [stale], packages: [Package("Other", "2.0")]);
        var staleInstance = Assert.Single(staleReport.Cards.SelectMany(c => c.Instances),
            i => i.Path == Folder && i.State != "SourceClaim");
        Assert.Equal("2.0", staleInstance.Version);
        Assert.DoesNotContain(staleInstance.Evidence, e => e.Detail.StartsWith("Conflict:", StringComparison.Ordinal));
        Assert.DoesNotContain(staleInstance.SourceVersions, v => v.Source == Manifest);

        var other = Package("Other", "2.0") with { Source = "UnrelatedSource" };
        var otherReport = IndexedCards.Build(Index(), [ManifestSource()], packages: [other]);
        var otherInstance = Assert.Single(otherReport.Cards.SelectMany(c => c.Instances),
            i => i.Path == Folder && i.State != "SourceClaim");
        Assert.Equal("2.0", otherInstance.Version);
        Assert.DoesNotContain(otherInstance.Evidence, e => e.Detail.StartsWith("Conflict:", StringComparison.Ordinal));
    }
}
