using System.Text;
using System.Text.Json.Nodes;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class RootCatalogPassportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedCatalogTargetHasOneCurrentPassportAcrossCollectionScopes(bool selectParent)
    {
        using var fixture = new ConfinedFixture();
        var parent = fixture.DirectoryAt("Collection");
        var suite = fixture.DirectoryAt("Collection/Suite");
        var orbit = fixture.DirectoryAt("Collection/Suite/Orbit");
        fixture.Write("Collection/Suite/Orbit/Orbit.exe", "fictional orbit"u8.ToArray());
        var exe = fixture.PathFor("Collection/Suite/Orbit/Orbit.exe");
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var app = CatalogStore.Add(catalog, suite, @"Orbit\Orbit.exe");
        var scope = selectParent ? parent : suite;
        var snapshot = CollectionHistory.Update(scope, history, catalog);
        Assert.Single(snapshot.Installations, i => i.MainExecutable == exe && i.CatalogId != null);
        var passports = CollectionHistory.ListPassports(history);
        var passport = Assert.Single(passports, p => p.InLatestSnapshot && p.Observations[^1].Executable == exe);
        Assert.Equal(app.Id, passport.Id);
        if (!selectParent)
        {
            Assert.Contains(CollectionHistory.LatestDiscoveryEvidence(history), e => e.Path == orbit);
            Assert.True(Assert.Single(snapshot.Installations, i => i.PhysicalPath == orbit).PassportIdentityAmbiguous);
        }

        var db = fixture.FileAt("index.sqlite");
        var index = PathIndex.Refresh(db, [scope]);
        var search = PathIndex.SearchInstallation(db, suite, "Orbit.exe", IndexSearchMode.Name);
        Assert.True(search.CoveredByRoot);
        Assert.Equal(exe, Assert.Single(search.Entries).Path);
        var products = CatalogStore.ReadCatalog(catalog);
        var proofs = PathIndex.VerifyCatalog(index, products, p => p == exe);
        var cards = ModuleRegistry.CreateBundled().BuildIndexedCards(index, catalog: products,
            passports: passports, identityProofs: proofs);
        var verified = Assert.Single(cards.Cards.SelectMany(c => c.Instances), i => i.State == "Verified");
        Assert.Equal(exe, verified.MainExecutable);
        Assert.Equal(passport.Id, verified.PassportId);
    }

    [Fact]
    public void ConfirmingNestedExecutableRetiresOnlyItsTentativePassport()
    {
        using var fixture = new ConfinedFixture();
        var suite = fixture.DirectoryAt("Suite");
        var first = fixture.DirectoryAt("Suite/Orbit");
        var second = fixture.DirectoryAt("Suite/OrbitCopy");
        fixture.Write("Suite/Orbit/Orbit.exe", "first fictional copy"u8.ToArray());
        fixture.Write("Suite/OrbitCopy/Orbit.exe", "second fictional copy"u8.ToArray());
        var history = fixture.FileAt("history.json");
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        CollectionHistory.Update(suite, history, catalog);
        var before = CollectionHistory.ListPassports(history);
        var tentative = Assert.Single(before, p => p.Observations[^1].Path == first);
        var independent = Assert.Single(before, p => p.Observations[^1].Path == second);
        var app = CatalogStore.Add(catalog, suite, @"Orbit\Orbit.exe");
        CollectionHistory.Update(suite, history, catalog);
        var after = CollectionHistory.ListPassports(history);
        Assert.False(Assert.Single(after, p => p.Id == tentative.Id).InLatestSnapshot);
        Assert.True(Assert.Single(after, p => p.Id == independent.Id).InLatestSnapshot);
        Assert.True(Assert.Single(after, p => p.Id == app.Id).InLatestSnapshot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitExecutableInSelectedRootGetsItsOwnPassport(bool multipleRoots)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps-extra");
        fixture.DirectoryAt("other");
        fixture.Write("apps/Root.exe", Encoding.UTF8.GetBytes("fictional root"));
        fixture.Write("apps-extra/Sibling.exe", Encoding.UTF8.GetBytes("fictional sibling"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var root = CatalogStore.Add(catalog, fixture.PathFor("apps"), "Root.exe");
        var sibling = CatalogStore.Add(catalog, fixture.PathFor("apps-extra"), "Sibling.exe");

        CollectionDelta Update() => multipleRoots
            ? CollectionHistory.UpdateRoots([fixture.PathFor("apps"), fixture.PathFor("other")], history, catalog)
            : CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);

        var initial = Update();
        Assert.Contains(initial.Installations, i => i.CatalogId == root.Id.ToString("N"));
        Assert.DoesNotContain(initial.Installations, i => i.CatalogId == sibling.Id.ToString("N"));
        var passport = Assert.Single(CollectionHistory.ListPassports(history), p => p.CatalogId == root.Id.ToString("N"));
        Assert.DoesNotContain(CollectionHistory.ListPassports(history), p => p.CatalogId == sibling.Id.ToString("N"));

        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var trace = new InstallerTraceEvidence(new(123, start, "fictional setup"), start.AddSeconds(1));
        trace.FileBegin(1, 123, start.AddSeconds(2), @"D:\Fictional\data", true);
        trace.FileEnd(1, start.AddSeconds(3), 0, 2);
        trace.ProcessStop(123, start.AddSeconds(4));
        CollectionHistory.AddPassportInstallerEvidence(history, passport.Id, trace.Snapshot("Stopped"), true);
        var evidence = Assert.Single(CollectionHistory.ShowPassport(history, passport.Id).InstallerEvidence);
        Assert.Equal(root.Sha256, evidence.CatalogSha256);

        var saved = JsonNode.Parse(File.ReadAllText(fixture.PathFor("history.json")))!;
        var installation = saved["Snapshots"]![0]!["Installations"]!.AsArray().Single()!;
        installation["RegisteredEntryPoints"] = new JsonArray();
        fixture.Write("unbound.json", Encoding.UTF8.GetBytes(saved.ToJsonString()));
        Assert.Throws<InvalidDataException>(() => CollectionHistory.ListPassports(fixture.PathFor("unbound.json")));

        // A replacement at the same path cannot use the old catalog identity.
        File.WriteAllText(fixture.FileAt("apps/Root.exe"), "fictional replacement");
        var changed = Update();
        Assert.DoesNotContain(changed.Installations, i => i.CatalogId == root.Id.ToString("N"));
        var historical = CollectionHistory.ShowPassport(history, passport.Id);
        Assert.False(historical.InLatestSnapshot);
        Assert.Single(historical.InstallerEvidence);
    }
}
