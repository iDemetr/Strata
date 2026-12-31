using System.Text;
using System.Text.Json.Nodes;
using CORE.History;
using CORE.Library;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class RootCatalogPassportTests
{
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
