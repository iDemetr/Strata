using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using CORE.Plugins.Sources;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InventoryVersionTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Exe = Folder + @"\Orbit.exe";
    private const string Manifest = Folder + @"\AppxManifest.xml";
    private const string RegistryKey = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Orbit";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    private sealed class Native : IInventoryNativeSource
    {
        public UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues) =>
            [RegistryRecord("2.0"), RegistryRecord("3.0")];
        public IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues) => [];
    }

    private static UnconventionalSource RegistryRecord(string? version, DateTimeOffset? observed = null) =>
        new(UnconventionalSourceKind.Registry, RegistryKey,
            JsonSerializer.Serialize(new { DisplayName = "Orbit", InstallLocation = Folder, DisplayVersion = version }),
            observed ?? Epoch, null);

    private static PathIndexDocument Index(bool executable) => new(1, [Root],
        [new(Folder, true, null, Epoch, false), new(Manifest, false, Epoch, Epoch, false),
            .. (executable ? new IndexEntry[] { new(Exe, false, Epoch, Epoch, false) } : [])], [], Epoch);

    [Fact]
    public void NormalizedManifestAndRegistryVersionsSurviveExportAndReplay()
    {
        var index = Index(false);
        var observation = InventorySources.Collect(index, _ =>
            "<Package><Identity Name='Orbit' Publisher='Fiction' Version='1.2.3.4'/><Properties>discard</Properties></Package>",
            new Native(), true, false);
        var replay = JsonSerializer.Deserialize<InventoryObservation>(JsonSerializer.Serialize(observation))!;
        Assert.DoesNotContain("discard", replay.Sources[0].Content);
        var evaluated = UnconventionalEvidence.Evaluate(index, replay.Sources, true);
        Assert.Contains(evaluated.Candidates, c => c.Version == "1.2.3.4" && c.CurrentSourceAndDirectory);
        Assert.Contains(evaluated.Candidates, c => c.Version == "2.0" && c.Conflicts.Any(x => x.Contains("3.0")));
        var card = Assert.Single(IndexedCards.Build(index, replay.Sources, includeRegistry: true).Cards);
        var instance = Assert.Single(card.Instances);
        Assert.Null(instance.Version);
        Assert.Equal(3, instance.SourceVersions.Length);
        Assert.Contains(instance.Evidence, e => e.Detail.StartsWith("Conflict:") && e.Detail.Contains("3.0"));
    }

    [Fact]
    public void StaleAndMissingVersionsCannotCreateVersionConflicts()
    {
        var index = Index(false);
        var sources = new[] { RegistryRecord("2.0"), RegistryRecord(null),
            RegistryRecord("3.0", Epoch.AddDays(-1)), RegistryRecord(new string('x', 129)) };
        var evaluated = UnconventionalEvidence.Evaluate(index, sources, true);
        Assert.All(evaluated.Candidates, c => Assert.Empty(c.Conflicts));
        var instance = Assert.Single(IndexedCards.Build(index, sources, includeRegistry: true).Cards).Instances[0];
        Assert.Equal("2.0", Assert.Single(instance.SourceVersions).Version);
        Assert.Contains(evaluated.Candidates, c => !c.CurrentSourceAndDirectory && c.Version == "3.0");
    }

    [Fact]
    public void ConflictingVersionsCannotGroupThroughAnUnknownVersion()
    {
        var index = Index(true);
        var conflicting = new[] { RegistryRecord("2.0"), RegistryRecord("3.0"), RegistryRecord(null) };
        var report = IndexedCards.Build(index, conflicting, includeRegistry: true);
        Assert.DoesNotContain(report.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
        Assert.Contains(report.Cards.SelectMany(c => c.Instances).SelectMany(i => i.Evidence),
            e => e.Detail.StartsWith("Conflict:", StringComparison.Ordinal));

        var consistent = new[] { RegistryRecord("2.0"), RegistryRecord(null) };
        var control = IndexedCards.Build(index, consistent, includeRegistry: true);
        Assert.Contains(control.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
    }

    [Fact]
    public void VerifiedCopyKeepsSourceVersionSeparateFromUserVersion()
    {
        var index = Index(true);
        var hash = new string('A', 64);
        var copy = new CatalogEntry(Guid.NewGuid(), Folder, "Orbit.exe", hash, "Orbit", null, null, [], false, false)
            { UserVersion = "user-edited" };
        var sources = new[] { RegistryRecord("2.0") };
        var report = IndexedCards.Build(index, sources, new ProductCatalog([], [copy]), includeRegistry: true,
            identityProofs: [new(Exe, hash, Epoch)]);
        var instance = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Equal("user-edited", instance.Version);
        Assert.Equal("2.0", Assert.Single(instance.SourceVersions).Version);
        var unverified = IndexedCards.Build(index, sources, new ProductCatalog([], [copy]), includeRegistry: true);
        Assert.Empty(Assert.Single(unverified.Cards, c => c.Kind == "CatalogCopy").Instances[0].SourceVersions);
    }
}
