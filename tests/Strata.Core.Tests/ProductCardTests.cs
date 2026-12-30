using System.Text;
using System.Text.Json.Nodes;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ProductCardTests
{
    [Fact]
    public void LegacyCatalogAndIndependentPassportsSurviveGroupingAndUngrouping()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/First");
        fixture.DirectoryAt("apps/Second");
        fixture.Write("apps/First/Editor.exe", Encoding.UTF8.GetBytes("fictional first"));
        fixture.Write("apps/Second/Editor.exe", Encoding.UTF8.GetBytes("fictional second"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/First"), "Editor.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/Second"), "Editor.exe");

        // Remove the new optional fields to represent an older catalog.
        var legacy = JsonNode.Parse(File.ReadAllText(catalog))!.AsObject();
        legacy.Remove("products");
        foreach (var entry in legacy["entries"]!.AsArray())
        {
            entry!.AsObject().Remove("productId");
            entry.AsObject().Remove("userVersion");
        }
        File.WriteAllText(fixture.PathFor("catalog.json"), legacy.ToJsonString());
        Assert.Empty(CatalogStore.ReadProducts(catalog));
        Assert.All(CatalogStore.Read(catalog), e => Assert.Null(e.ProductId));
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);

        var card = CatalogStore.CreateProduct(catalog, "Editor", ProductKind.Application);
        Assert.Throws<ArgumentException>(() => CatalogStore.AssignProduct(catalog, first.Id, card.Id, false));
        CatalogStore.AssignProduct(catalog, first.Id, card.Id, true);
        CatalogStore.AssignProduct(catalog, second.Id, card.Id, true);
        CatalogStore.SetUserVersion(catalog, first.Id, "1.0");
        CatalogStore.SetUserVersion(catalog, second.Id, "2.0");
        CatalogStore.Edit(catalog, first.Id, new(Favorite: true));

        var saved = CatalogStore.ReadCatalog(catalog);
        var view = Assert.Single(ProductCards.Views(saved.Products, saved.Entries));
        Assert.Equal(2, view.Copies.Length);
        Assert.True(view.Copies.Single(e => e.Id == first.Id).Favorite);
        Assert.False(view.Copies.Single(e => e.Id == second.Id).Favorite);
        Assert.Equal("1.0", view.Copies.Single(e => e.Id == first.Id).UserVersion);
        Assert.Equal("2.0", view.Copies.Single(e => e.Id == second.Id).UserVersion);
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        Assert.Equal(first.Id, CollectionHistory.ShowPassport(history, first.Id).Id);
        Assert.Equal(second.Id, CollectionHistory.ShowPassport(history, second.Id).Id);

        CatalogStore.AssignProduct(catalog, first.Id, null, true);
        saved = CatalogStore.ReadCatalog(catalog);
        Assert.Null(saved.Entries.Single(e => e.Id == first.Id).ProductId);
        Assert.Equal(card.Id, saved.Entries.Single(e => e.Id == second.Id).ProductId);
        Assert.Equal("1.0", saved.Entries.Single(e => e.Id == first.Id).UserVersion);
        Assert.Equal(card.Id, Assert.Single(saved.Products).Id);
    }

    [Fact]
    public void SystemFilterIsReversibleAndDoesNotHideOrdinaryApplications()
    {
        var app = new ProductCard(Guid.NewGuid(), "Ordinary", ProductKind.Application);
        var system = new ProductCard(Guid.NewGuid(), "System", ProductKind.SystemComponent);
        var runtime = new ProductCard(Guid.NewGuid(), "Runtime", ProductKind.Runtime);
        CatalogEntry Copy(Guid? product) => new(Guid.NewGuid(), "fictional", "test.exe",
            new string('A', 64), "Same name", null, null, [], false, false) { ProductId = product };
        CatalogEntry[] copies = [Copy(app.Id), Copy(system.Id), Copy(runtime.Id), Copy(null)];
        ProductCard[] cards = [app, system, runtime];
        Assert.Equal(new[] { copies[0], copies[3] }, ProductCards.Visible(copies, cards));
        Assert.Equal(copies, ProductCards.Visible(copies, cards, includeSystem: true));
        Assert.Equal(4, copies.Length);
    }

    [Fact]
    public void ChangedAlternateCannotBindDiscoveryToSelectedCopy()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("app");
        fixture.Write("app/Primary.exe", Encoding.UTF8.GetBytes("fictional primary"));
        fixture.Write("app/Alternate.exe", Encoding.UTF8.GetBytes("fictional alternate"));
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("app"), "Primary.exe");
        entry = CatalogStore.AddTarget(catalog, entry.Id, "Alternate.exe");
        File.WriteAllBytes(fixture.PathFor("app/Alternate.exe"), Encoding.UTF8.GetBytes("fictional replacement"));
        var checkedEntries = new[] { (entry, CatalogStore.Check(entry)) };
        var observation = new DiscoveryEntry(entry.Path, "Alternate", TypeEntity.Unknow,
            DiscoveryStatus.FolderRunnable, fixture.PathFor("app/Alternate.exe"), [], [], false)
            { Uncertainty = DiscoveryUncertainty.None };
        Assert.Null(BrowseCommands.MatchCatalog(observation, checkedEntries));
        var selected = observation with { MainExecutable = fixture.PathFor("app/Primary.exe") };
        Assert.Equal(entry.Id, BrowseCommands.MatchCatalog(selected, checkedEntries)?.Id);
        Assert.Null(BrowseCommands.MatchCatalog(selected with { Ambiguous = true }, checkedEntries));
        Assert.Null(BrowseCommands.MatchCatalog(selected with { Uncertainty = DiscoveryUncertainty.CompetingRoles }, checkedEntries));
        File.WriteAllBytes(fixture.PathFor("app/Primary.exe"), Encoding.UTF8.GetBytes("fictional replacement primary"));
        var changed = new[] { (entry, CatalogStore.Check(entry)) };
        Assert.Equal(CatalogStatus.Changed, changed[0].Item2);
        Assert.Null(BrowseCommands.MatchCatalog(selected, changed));
    }

    [Fact]
    public void BrowseShowsOneCardWithSeparateVersionsAndReversibleSystemFilter()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("first");
        fixture.DirectoryAt("second");
        fixture.DirectoryAt("runtime");
        fixture.Write("first/Editor.exe", Encoding.UTF8.GetBytes("fictional first"));
        fixture.Write("second/Editor.exe", Encoding.UTF8.GetBytes("fictional second"));
        fixture.Write("runtime/Runtime.exe", Encoding.UTF8.GetBytes("fictional runtime"));
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("first"), "Editor.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("second"), "Editor.exe");
        var runtime = CatalogStore.Add(catalog, fixture.PathFor("runtime"), "Runtime.exe");
        var card = CatalogStore.CreateProduct(catalog, "Grouped Editor", ProductKind.Application);
        var system = CatalogStore.CreateProduct(catalog, "Runtime", ProductKind.Runtime);
        CatalogStore.AssignProduct(catalog, first.Id, card.Id, true);
        CatalogStore.AssignProduct(catalog, second.Id, card.Id, true);
        CatalogStore.AssignProduct(catalog, runtime.Id, system.Id, true);
        CatalogStore.SetUserVersion(catalog, first.Id, "1.0");
        CatalogStore.SetUserVersion(catalog, second.Id, "2.0");

        using var output = new StringWriter();
        Assert.True(BrowseCommands.Run(["browse", "--catalog", catalog, "--products", "--search", "Grouped Editor"], output));
        var text = output.ToString();
        Assert.Equal(1, text.Split("Product: Grouped Editor").Length - 1);
        Assert.Contains(first.Id.ToString(), text);
        Assert.Contains(second.Id.ToString(), text);
        Assert.Contains("Version (user): 1.0", text);
        Assert.Contains("Version (user): 2.0", text);
        Assert.DoesNotContain(runtime.Id.ToString(), text);
        using var normal = new StringWriter();
        BrowseCommands.Run(["browse", "--catalog", catalog, "--products"], normal);
        Assert.DoesNotContain(runtime.Id.ToString(), normal.ToString());
        using var systemOutput = new StringWriter();
        BrowseCommands.Run(["browse", "--catalog", catalog, "--products", "--system"], systemOutput);
        Assert.Contains(runtime.Id.ToString(), systemOutput.ToString());
        Assert.Contains("Version (user): unknown", systemOutput.ToString());
    }

    [Fact]
    public void InvalidAssociationsAreRejectedWithoutChangingOtherCopies()
    {
        var card = new ProductCard(Guid.NewGuid(), "Editor", ProductKind.Application);
        var copy = new CatalogEntry(Guid.NewGuid(), "fictional", "test.exe",
            new string('A', 64), "Editor", null, null, [], false, false);
        Assert.Throws<ArgumentException>(() => ProductCards.Assign([copy], [card], copy.Id, Guid.NewGuid(), true));
        Assert.Throws<ArgumentException>(() => ProductCards.Assign([copy], [card], Guid.NewGuid(), card.Id, true));
        Assert.Null(copy.ProductId);
        Assert.Throws<InvalidDataException>(() => ProductCards.Validate([card], [copy with { ProductId = Guid.NewGuid() }]));
    }
}
