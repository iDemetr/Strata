using CORE.Indexing;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedPackageEvidenceTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Example";
    private const string Other = Root + @"\Other";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    private static PathIndexDocument Index(bool stale = false) => new(1, [Root],
        [new(Folder, true, Epoch, Epoch, stale), new(Other, true, Epoch, Epoch, false)], [], Epoch);

    private static IndexedPackageRecord Package(string id, string name, string? version, string directory = Folder,
        DateTimeOffset? observed = null) => new(id, name, version, directory, "FictionSource", observed ?? Epoch, ["Registration"]);

    private const string Alias = @"R:\Alias";
    private static PathIndexDocument VolumeIndex() => new(1, [Root],
        [new(Root, true, Epoch, Epoch, false), new(Folder, true, Epoch, Epoch, false),
            new(Path.Combine(Folder, "Example.exe"), false, Epoch, Epoch, false),
            new(Path.Combine(Folder, "AppxManifest.xml"), false, Epoch, Epoch, false)], [], Epoch)
    {
        AllVolumes = true,
        Topology = new(Epoch, [new("fiction-volume", [Root, Alias], Root, true, Epoch, null)], [])
    };

    private static UnconventionalSource RegistryAt(string path) => new(UnconventionalSourceKind.Registry,
        @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fiction",
        System.Text.Json.JsonSerializer.Serialize(new { DisplayName = "Example", InstallLocation = path, DisplayVersion = "1" }),
        Epoch, null);

    [Fact]
    public void AliasDirectoryClaimsJoinOneObservationAndRetainRecordedLocation()
    {
        var raw = Alias + @"\Example\";
        var source = RegistryAt(raw);
        var package = Package("example", "Example", "1", raw);
        var candidate = Assert.Single(UnconventionalEvidence.Evaluate(VolumeIndex(), [source], true).Candidates);
        Assert.Equal(Folder, candidate.Directory);
        Assert.Equal(raw, candidate.RecordedDirectory);
        var report = IndexedCards.Build(VolumeIndex(), [source], packages: [package], includeRegistry: true);
        var instance = Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == Folder);
        Assert.Contains(instance.Evidence, e => e.Detail.Contains(raw, StringComparison.Ordinal));
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("example / Example / version: 1"));
        Assert.DoesNotContain(report.Cards, c => c.Kind == "Package");
    }

    [Fact]
    public void AliasManifestConflictsWithCurrentPackageVersion()
    {
        var source = new UnconventionalSource(UnconventionalSourceKind.ApplicationManifest,
            Alias + @"\Example\AppxManifest.xml",
            """<Package><Identity Name="Example" Version="1.0.0.0" /></Package>""", Epoch, Epoch);
        var package = Package("example", "Example", "2.0.0.0", Alias + @"\Example\") with
            { Source = "WindowsPackageManager" };
        var candidate = Assert.Single(UnconventionalEvidence.Evaluate(VolumeIndex(), [source]).Candidates);
        Assert.Equal(Folder, candidate.Directory);
        Assert.True(candidate.CurrentSourceAndDirectory);
        var report = IndexedCards.Build(VolumeIndex(), [source], packages: [package]);
        var card = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Folder));
        Assert.Equal("Unresolved", card.Kind);
        var instance = Assert.Single(card.Instances);
        Assert.Null(instance.Version);
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflict: AppX identity Example") &&
            e.Detail.Contains("1.0.0.0") && e.Detail.Contains("2.0.0.0"));
    }

    [Fact]
    public void SelectedRootWithTrailingSeparatorIsAClaimOnlyForThatRoot()
    {
        var index = new PathIndexDocument(1, [Root], [new(Root, true, Epoch, Epoch, false),
            new(Folder, true, Epoch, Epoch, false)], [], Epoch);
        var candidate = Assert.Single(UnconventionalEvidence.Evaluate(index, [RegistryAt(Root + @"\")], true).Candidates);
        Assert.Equal(Root, candidate.Directory);
        Assert.True(candidate.CurrentSourceAndDirectory);
        var report = IndexedCards.Build(index, [RegistryAt(Root + @"\")], includeRegistry: true);
        Assert.Contains(report.Cards.SelectMany(c => c.Instances), i => i.Path == Root && i.State == "DirectoryClaim");
        Assert.DoesNotContain(report.Cards.SelectMany(c => c.Instances), i => i.Path == Folder);
    }

    [Fact]
    public void InvalidBlockedOfflineAndOlderLocationsCannotJoin()
    {
        var index = VolumeIndex();
        var raw = Alias + @"\Example\";
        var offline = index with { Topology = index.Topology! with
        {
            Volumes = [index.Topology.Volumes[0] with { Available = false }]
        } };
        var blockedRaw = index with { Issues = [new(Alias, "Fictional issue")] };
        var blockedTarget = index with { Issues = [new(Root, "Fictional issue")] };
        var oldTarget = index with { Entries = index.Entries.Select(e =>
            e.Path == Folder ? e with { LastSeenUtc = Epoch.AddDays(-1) } : e).ToArray() };
        foreach (var (snapshot, location) in new[]
        {
            (index, Alias + @"\..\Example"), (blockedRaw, raw), (blockedTarget, raw),
            (offline, raw), (oldTarget, raw)
        })
        {
            var report = IndexedCards.Build(snapshot, [RegistryAt(location)],
                packages: [Package("example", "Example", "1", location)], includeRegistry: true);
            Assert.Contains(report.Cards, c => c.Kind == "Package");
            Assert.DoesNotContain(report.Cards.SelectMany(c => c.Instances), i =>
                i.Path == Folder && i.Evidence.Any(e => e.Detail.Contains("example / Example / version: 1")));
            Assert.DoesNotContain(report.Cards.SelectMany(c => c.Instances), i =>
                i.Path == Folder && i.Evidence.Any(e => e.Source.Contains("Uninstall")));
        }
        var oldAlias = IndexedCards.Build(index, [RegistryAt(raw) with { ObservedUtc = Epoch.AddDays(-1) }],
            packages: [Package("example", "Example", "1", raw, Epoch.AddDays(-1))], includeRegistry: true);
        Assert.Contains(oldAlias.Cards, c => c.Kind == "Package");
        Assert.DoesNotContain(oldAlias.Cards.SelectMany(c => c.Instances), i =>
            i.Path == Folder && i.Evidence.Any(e => e.Source.Contains("Uninstall") ||
                e.Detail.Contains("example / Example / version: 1")));
    }

    [Fact]
    public void DirectoryClaimKeepsEveryConflictingPackageWithoutLaunchOrVersion()
    {
        const string key = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fiction";
        var source = new UnconventionalSource(UnconventionalSourceKind.Registry, key,
            """{"DisplayName":"Example","InstallLocation":"Q:\\Fiction\\Example","DisplayVersion":null}""", Epoch, null);
        var report = IndexedCards.Build(Index(), sources: [source], includeRegistry: true,
            packages: [Package("one", "First", "1"), Package("two", "Second", "2")]);
        var instance = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Folder)).Instances[0];
        Assert.Equal("DirectoryClaim", instance.State);
        Assert.Null(instance.MainExecutable);
        Assert.Null(instance.Version);
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("one / First / version: 1"));
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("two / Second / version: 2"));
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflicting package"));
        Assert.DoesNotContain(report.Cards, c => c.Kind == "Package");
        Assert.All(instance.Evidence, e => Assert.False(e.Confirmed));
    }

    [Fact]
    public void StaleAndOtherDirectoryPackagesStayStandalone()
    {
        var report = IndexedCards.Build(Index(stale: true),
            packages: [Package("stale-folder", "Old", "1"), Package("other", "Other", "2", Other),
                Package("old-record", "Old record", "3", Other, Epoch.AddDays(-1))]);
        Assert.Equal(3, report.Cards.Count(c => c.Kind == "Package"));
        Assert.Contains(report.Cards, c => c.Kind == "Package" && c.Instances[0].Version == "3");
    }

    [Fact]
    public void ExecutableFolderKeepsVersionConflictsAndIgnoresUnrelatedClaims()
    {
        var index = Index() with
        {
            Entries = [.. Index().Entries, new(Path.Combine(Folder, "Example.exe"), false, Epoch, Epoch, false)]
        };
        var current = Package("same", "Example", "1");
        var secondVersion = Package("same", "Example", "2");
        var stale = Package("same", "Example", "old", Folder, Epoch.AddDays(-1));
        var other = Package("same", "Example", "other", Other);
        IndexedCardInstance Instance(IndexedCardReport report) =>
            Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == Folder && i.State != "SourceClaim");

        var report = IndexedCards.Build(index, packages: [current, secondVersion, stale, other]);
        var conflict = Instance(report);
        Assert.Null(conflict.Version);
        Assert.Contains(conflict.Evidence, e => e.Detail.Contains("Conflicting package"));
        Assert.Contains(conflict.Evidence, e => e.Detail.Contains("version: 1"));
        Assert.Contains(conflict.Evidence, e => e.Detail.Contains("version: 2"));
        Assert.DoesNotContain(conflict.Evidence, e => e.Detail.Contains("version: old") || e.Detail.Contains("version: other"));
        var standalone = report.Cards.Where(c => c.Kind == "Package").ToArray();
        Assert.Equal(2, standalone.Length);
        Assert.Contains(standalone, c => c.Instances[0].Path == Folder && c.Instances[0].Version == "old");
        Assert.Contains(standalone, c => c.Instances[0].Path == Other && c.Instances[0].Version == "other");
        Assert.Equal(2, standalone.Select(c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var reversed = IndexedCards.Build(index, packages: [other, stale, secondVersion, current])
            .Cards.Where(c => c.Kind == "Package").ToDictionary(c => c.Instances[0].Version!, c => c.Key);
        foreach (var card in standalone) Assert.Equal(card.Key, reversed[card.Instances[0].Version!]);

        var single = Instance(IndexedCards.Build(index, packages: [current, stale, other]));
        Assert.Equal("1", single.Version);
        Assert.DoesNotContain(single.Evidence, e => e.Detail.Contains("Conflicting package") ||
            e.Detail.Contains("version: old") || e.Detail.Contains("version: other"));
    }

    [Fact]
    public void IdenticalClaimsFromDifferentSourceNamespacesDoNotAssignVersion()
    {
        var index = Index() with
        {
            Entries = [.. Index().Entries, new(Path.Combine(Folder, "Example.exe"), false, Epoch, Epoch, false)]
        };
        var first = Package("same", "Example", "1") with { Source = "SourceA" };
        var second = first with { Source = "SourceB" };
        var report = IndexedCards.Build(index, packages: [first, second]);
        var instance = Assert.Single(report.Cards.SelectMany(c => c.Instances),
            i => i.Path == Folder && i.State != "SourceClaim");
        Assert.Null(instance.Version);
        Assert.Null(instance.MainExecutable);
        Assert.Contains(instance.Evidence, e => e.Source == "SourceA" && e.Detail.Contains("same / Example / version: 1"));
        Assert.Contains(instance.Evidence, e => e.Source == "SourceB" && e.Detail.Contains("same / Example / version: 1"));
        Assert.Contains(instance.Evidence, e => e.Detail.Contains("Conflicting package") &&
            e.Detail.Contains("SourceA") && e.Detail.Contains("SourceB"));
    }

    [Fact]
    public void StandaloneKeysSurviveEpochChangesAndInputReordering()
    {
        var a = Package("same", "Example", "1", Folder, Epoch.AddDays(-10));
        var b = Package("same", "Example", "2", Other, Epoch.AddDays(-10));
        Dictionary<string, string> Keys(IndexedPackageRecord[] packages) =>
            IndexedCards.Build(Index(), packages: packages).Cards.Where(c => c.Kind == "Package")
                .ToDictionary(c => c.Instances[0].Version!, c => c.Key);
        var original = Keys([a, b]);
        var shifted = Keys([b with { ObservedUtc = Epoch.AddDays(-9), Evidence = ["Updated"] },
            a with { ObservedUtc = Epoch.AddDays(-9), Evidence = ["Updated"] }]);
        Assert.NotEqual(original["1"], original["2"]);
        Assert.Equal(original["1"], shifted["1"]);
        Assert.Equal(original["2"], shifted["2"]);
        Assert.Equal("package:FictionSource:same", Keys([a])["1"]);
    }
}
